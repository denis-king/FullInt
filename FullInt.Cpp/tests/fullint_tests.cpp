// FullInt C++ against GMP (mpz) as the reference: every operation on random and edge values,
// sizes from one word to Toom-3 range, all sign combinations; plus the C# semantics that GMP
// does not define the same way (parse prefixes, hex format).
#include <fullnumerics/BurnikelZiegler.h>
#include <fullnumerics/NewtonDivision.h>
#include <fullnumerics/FullInt.h>
#include <fullnumerics/Karatsuba.h>
#include <fullnumerics/kernels.h>
#include <fullnumerics/Tuning.h>
#include <gmp.h>

namespace fullnumerics::detail { extern int GcdDoubleFrom, JacobiEuclidFrom, JacobiDoubleFrom, GcdHalfFrom, GcdLeafBits, ExtendedGcdHalfFrom, JacobiHalfFrom; }   // Gcd.cpp: the thresholds, moved by tests
namespace fullnumerics::detail { extern int ModPowMontgomeryUpTo, ModPowRedcFrom; }   // ModPow.cpp: Montgomery or plain, moved by a test
namespace fullnumerics
{
using detail::GcdDoubleFrom, detail::JacobiEuclidFrom, detail::JacobiDoubleFrom, detail::GcdHalfFrom, detail::GcdLeafBits,
    detail::ExtendedGcdHalfFrom, detail::JacobiHalfFrom, detail::ModPowMontgomeryUpTo, detail::ModPowRedcFrom;
}

#include <algorithm>
#include <cctype>
#include <chrono>
#include <future>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <fstream>
#include <iterator>
#include <limits>
#include <random>
#include <stdexcept>
#include <string>
#include <cstring>
#include <vector>

using fullnumerics::FullInt;

namespace {

int failures = 0;
long checks = 0;

#define CHECK(cond, what)                                                          \
    do                                                                             \
    {                                                                              \
        checks++;                                                                  \
        if (!(cond))                                                               \
        {                                                                          \
            failures++;                                                            \
            if (failures <= 20) std::printf("FAIL %s:%d %s\n", __FILE__, __LINE__, std::string(what).c_str()); \
        }                                                                          \
    } while (0)

struct Mpz
{
    mpz_t v;
    Mpz() { mpz_init(v); }
    ~Mpz() { mpz_clear(v); }
    Mpz(const Mpz&) = delete;
    Mpz& operator=(const Mpz&) = delete;
};

void ToMpz(const FullInt& x, mpz_t out)
{
    auto w = x.Words();
    mpz_import(out, w.size(), 1, sizeof(uint64_t), 0, 0, w.data());   // order 1: most significant word first
    if (x.IsNegative()) mpz_neg(out, out);
}

std::string MpzDec(const mpz_t v)
{
    std::vector<char> buf(mpz_sizeinbase(v, 10) + 2);
    mpz_get_str(buf.data(), 10, v);
    return buf.data();
}

bool Same(const FullInt& x, const mpz_t expected)
{
    Mpz t;
    ToMpz(x, t.v);
    return mpz_cmp(t.v, expected) == 0;
}

std::mt19937_64 rng(20261114);

FullInt RandomValue(int words)
{
    std::vector<uint64_t> w(words);
    int kind = (int)(rng() % 8);
    for (auto& x : w) x = rng();
    if (kind == 0) for (auto& x : w) x = ~0ull;                         // all ones
    if (kind == 1) { for (auto& x : w) x = 0; w[0] = 1ull << (rng() % 64); }   // a power of two
    if (kind == 2 && words > 1) w[words - 1] = 0;                        // low zero word
    if (w[0] == 0) w[0] = 1;
    return FullInt((rng() & 1) != 0, fullnumerics::CSpan(w));
}

std::string Desc(const char* op, const FullInt& a, const FullInt& b)
{
    return std::string(op) + " a(" + std::to_string(a.Length()) + (a.IsNegative() ? "w,-) b(" : "w,+) b(") +
           std::to_string(b.Length()) + (b.IsNegative() ? "w,-)" : "w,+)");
}

void CheckPair(const FullInt& a, const FullInt& b)
{
    Mpz ma, mb, e, e2;
    ToMpz(a, ma.v);
    ToMpz(b, mb.v);

    mpz_add(e.v, ma.v, mb.v);
    CHECK(Same(a + b, e.v), Desc("add", a, b));
    mpz_sub(e.v, ma.v, mb.v);
    CHECK(Same(a - b, e.v), Desc("sub", a, b));
    mpz_mul(e.v, ma.v, mb.v);
    CHECK(Same(a * b, e.v), Desc("mul", a, b));

    if (!b.IsZero())
    {
        mpz_tdiv_qr(e.v, e2.v, ma.v, mb.v);   // truncating, as C#/BigInteger
        CHECK(Same(a / b, e.v), Desc("div", a, b));
        CHECK(Same(a % b, e2.v), Desc("mod", a, b));
        FullInt r;
        FullInt q = fullnumerics::detail::FullIntEngine::div(a, b, r);
        CHECK(Same(q, e.v) && Same(r, e2.v), Desc("divrem", a, b));
    }

    mpz_and(e.v, ma.v, mb.v);
    CHECK(Same(a & b, e.v), Desc("and", a, b));
    mpz_ior(e.v, ma.v, mb.v);
    CHECK(Same(a | b, e.v), Desc("or", a, b));
    mpz_xor(e.v, ma.v, mb.v);
    CHECK(Same(a ^ b, e.v), Desc("xor", a, b));

    int c = mpz_cmp(ma.v, mb.v);
    c = c < 0 ? -1 : c > 0 ? 1 : 0;
    CHECK(fullnumerics::detail::FullIntEngine::Compare(a, b) == c, Desc("compare", a, b));
    CHECK((a == b) == (c == 0) && (a < b) == (c < 0) && (a > b) == (c > 0), Desc("relational", a, b));
}

void CheckSingle(const FullInt& a)
{
    Mpz ma, e;
    ToMpz(a, ma.v);

    std::string dec = MpzDec(ma.v);
    CHECK(a.ToString() == dec, "ToString(10) " + dec.substr(0, 40));
    CHECK(FullInt::Parse(dec) == a, "Parse(dec) " + dec.substr(0, 40));

    std::string hex = a.ToString(16);
    std::vector<char> buf(mpz_sizeinbase(ma.v, 16) + 2);
    mpz_abs(e.v, ma.v);
    mpz_get_str(buf.data(), -16, e.v);   // upper case
    CHECK(hex == std::string(a.IsNegative() ? "-" : "") + buf.data(), "ToString(16) " + hex.substr(0, 40));
    CHECK(FullInt::Parse(hex, 16) == a, "Parse(hex, 16) " + hex.substr(0, 40));

    for (int base : { 2, 8 })
    {
        std::vector<char> b2(mpz_sizeinbase(ma.v, base) + 2);
        mpz_get_str(b2.data(), base, ma.v);
        CHECK(a.ToString(base) == b2.data(), "ToString(" + std::to_string(base) + ")");
        CHECK(FullInt::Parse(b2.data(), base) == a, "Parse(text, " + std::to_string(base) + ")");
    }
    std::string absText = Abs(a).ToString();
    CHECK(FullInt::Parse(std::string(a.IsNegative() ? "-000" : "000") + absText) == a, "Parse: leading zeros are decimal");

    mpz_neg(e.v, ma.v);
    CHECK(Same(-a, e.v), "negate");
    mpz_com(e.v, ma.v);
    CHECK(Same(~a, e.v), "not");

    for (int s : { 0, 1, 13, 63, 64, 65, 127, 128, 200, 1000 })
    {
        mpz_mul_2exp(e.v, ma.v, s);
        CHECK(Same(a << s, e.v), "shl " + std::to_string(s));
        mpz_fdiv_q_2exp(e.v, ma.v, s);   // arithmetic: rounds toward negative infinity
        CHECK(Same(a >> s, e.v), "shr " + std::to_string(s));
        CHECK(Same(a << -s, e.v), "shl negative " + std::to_string(s));
    }
}

// the BigInteger-parity helpers (as C#): Max / Min / Clamp / CopySign / the magnitudes, the
// logarithms against <cmath> on values that are exact doubles, IsPowerOfTwo, Log2; the number
// theory stubs check their arguments already
// the greatest common divisor and the least common multiple against GMP: both Lehmer ways (the
// threshold moved to 2 and out of reach), random values, a common factor, Fibonacci neighbours
void GcdAgainstGmp()
{
    using namespace fullnumerics;
    int saved = GcdDoubleFrom;
    auto check = [](const FullInt& a, const FullInt& b)
    {
        Mpz ma, mb, e;
        ToMpz(a, ma.v);
        ToMpz(b, mb.v);
        mpz_gcd(e.v, ma.v, mb.v);
        CHECK(Same(GreatestCommonDivisor(a, b), e.v), Desc("gcd", a, b));
        CHECK(Same(GreatestCommonDivisor(b, a), e.v), Desc("gcd swapped", a, b));
        mpz_lcm(e.v, ma.v, mb.v);
        CHECK(Same(LeastCommonMultiple(a, b), e.v), Desc("lcm", a, b));
    };
    for (int from : { 96, 2, 1 << 30 })
    {
        GcdDoubleFrom = from;
        for (int i = 0; i < 1500; i++)
        {
            int wa = 1 + (int)(rng() % (i % 25 == 0 ? 250 : 12)), wb = 1 + (int)(rng() % (i % 25 == 0 ? 250 : 12));
            FullInt a = RandomValue(wa), b = RandomValue(wb), c = RandomValue(1 + (int)(rng() % 6));
            check(a, b);
            check(a * c, b * c);
        }
        check(FullInt(0), FullInt(0));
        check(FullInt(0), FullInt(-7));
        FullInt f0(0), f1(1);
        for (int i = 0; i < 4000; i++) { FullInt t = f0 + f1; f0 = f1; f1 = t; }
        check(f1, f0);
        check(f1 * FullInt(6), f0 * FullInt(4));
        for (int i = 0; i < 300; i++)
        {
            // just over 128 bits (the two halves' window is nearly the whole numbers), and lengths
            // a word or more apart
            FullInt top = FullInt(1) << (128 + (int)(rng() % 8));
            check(top + Abs(RandomValue(2)), (top >> 1) + Abs(RandomValue(2)));
            check(RandomValue(3 + i % 5), RandomValue(2 + i % 5));
        }
    }
    GcdDoubleFrom = saved;
}

// the half gcd from short lengths, its recursion deep (a small leaf): the gcd and the Jacobi symbol
// against GMP, the extended gcd by Bezout's relation and the canonical cofactor, on random,
// common-factor, Fibonacci and near-equal operands
void HalfGcdAgainstGmp()
{
    using namespace fullnumerics;
    int savedFrom = GcdHalfFrom, savedLeaf = GcdLeafBits, savedExt = ExtendedGcdHalfFrom, savedJacobi = JacobiHalfFrom;
    auto check = [](const FullInt& a, const FullInt& b)
    {
        Mpz ma, mb, e;
        ToMpz(a, ma.v);
        ToMpz(b, mb.v);
        mpz_gcd(e.v, ma.v, mb.v);
        CHECK(Same(GreatestCommonDivisor(a, b), e.v), Desc("half gcd", a, b));
        FullInt x, y, g = ExtendedGcd(a, b, x, y);
        CHECK(Same(g, e.v), "half gcd extended: gcd");
        CHECK(a * x + b * y == g, "half gcd extended: Bezout");
        if (!b.IsZero())
        {
            FullInt m = Abs(b) / g, x2 = x << 1;
            CHECK(x2 > -m && x2 <= m, "half gcd extended: canonical");
        }
    };
    auto jacobi = [](const FullInt& a, const FullInt& b)
    {
        FullInt n = Abs(b) | FullInt(1);
        Mpz ma, mn;
        ToMpz(a, ma.v);
        ToMpz(n, mn.v);
        CHECK(JacobiSymbol(a, n) == mpz_jacobi(ma.v, mn.v), Desc("half gcd Jacobi", a, n));
    };
    for (auto [from, leaf] : { std::pair{3, 64 * 3}, std::pair{6, 64 * 12}, std::pair{20, 64 * 40} })
    {
        GcdHalfFrom = from;
        ExtendedGcdHalfFrom = from;
        GcdLeafBits = leaf;
        JacobiHalfFrom = from;
        for (int i = 0; i < 120; i++)
        {
            int words = 8 + (int)(rng() % (i % 10 == 0 ? 400 : 80));
            FullInt a = Abs(RandomValue(words)), b = Abs(RandomValue(words));
            if (i % 4 == 1) { FullInt c = Abs(RandomValue(words / 2)) + FullInt(1); a = a * c; b = b * c; }
            if (i % 4 == 2) b = a - Abs(RandomValue(2));
            if (i % 2 == 0) a = -a;
            check(a, b);
            jacobi(a, b);
            jacobi(b - FullInt(1), b);
        }
        FullInt f0(0), f1(1);
        for (int i = 0; i < 20000; i++) { FullInt t = f0 + f1; f0 = f1; f1 = t; }
        check(f1, f0);
        jacobi(f0, f1);
        jacobi(f0 << 1, f1);
    }
    GcdHalfFrom = savedFrom;
    GcdLeafBits = savedLeaf;
    ExtendedGcdHalfFrom = savedExt;
    JacobiHalfFrom = savedJacobi;
}

// ModPow against mpz_powm (GMP's sign rule differs: it gives a non-negative result, so the
// expected value takes the sign of value^exponent, as BigInteger): both ways (Montgomery up to
// any length, never), odd and even moduli, signs, zeros, exponent 0
void ModPowAgainstGmp()
{
    using namespace fullnumerics;
    int saved = ModPowMontgomeryUpTo;
    auto check = [](const FullInt& v, const FullInt& e, const FullInt& m)
    {
        Mpz mv, me, mm, r;
        ToMpz(v, mv.v);
        ToMpz(e, me.v);
        ToMpz(m, mm.v);
        mpz_abs(mm.v, mm.v);
        if (mpz_cmp_ui(mm.v, 1) == 0) mpz_set_ui(r.v, 0);
        else
        {
            mpz_t av;
            mpz_init(av);
            mpz_abs(av, mv.v);
            mpz_powm(r.v, av, me.v, mm.v);
            mpz_clear(av);
            if (mpz_sgn(mv.v) < 0 && mpz_odd_p(me.v)) mpz_neg(r.v, r.v);
        }
        CHECK(Same(ModPow(v, e, m), r.v), Desc("ModPow", v, m));
    };
    int savedRedc = ModPowRedcFrom;
    for (int upTo : { 1 << 30, 0 })
    for (int redc : { 12, 1, 1 << 30 })
    {
        ModPowMontgomeryUpTo = upTo;
        ModPowRedcFrom = redc;
        for (int i = 0; i < 300; i++)
        {
            int wm = 1 + (int)(rng() % (i % 30 == 0 ? 60 : 10));
            FullInt m = Abs(RandomValue(wm));
            if (m.IsZero()) m = FullInt(3);
            if (i % 2 == 0 && m.IsEven()) m = m + FullInt(1);
            FullInt v = RandomValue(1 + (int)(rng() % (wm + 1)));
            FullInt e = Abs(RandomValue(1 + (int)(rng() % 3))) >> (int)(rng() % 150);
            check(v, e, i % 3 == 0 ? -m : m);
        }
        FullInt p = Pow(FullInt(2), 521) - FullInt(1);
        for (const FullInt& v : { FullInt(0), FullInt(1), FullInt(-1), FullInt(2), FullInt(-2), p, -p })
            for (const FullInt& e : { FullInt(0), FullInt(1), FullInt(2), FullInt(3), FullInt(64), p - FullInt(2) })
                for (const FullInt& m : { FullInt(1), FullInt(-1), FullInt(2), FullInt(7), FullInt(8), p, p * FullInt(2), Pow(FullInt(2), 640) })
                    check(v, e, m);
        CHECK(ModPow(FullInt(3), p - FullInt(1), p).IsOne(), "Fermat");
    }
    ModPowMontgomeryUpTo = saved;
    ModPowRedcFrom = savedRedc;
}

// the in-place DivRem (every aliasing of the results and the operands) and the one-word
// operations against GMP (mpz_tdiv_qr, mpz_mul_ui, mpz_tdiv_q_ui with |r|), signs and zeros
// the rounded quotient from GMP's floor quotient and the two neighbours' distances
void RoundedReference(mpz_t out, mpz_srcptr a, mpz_srcptr b, fullnumerics::RoundingMode mode)
{
    using fullnumerics::RoundingMode;
    Mpz lo, hi, t, u;
    mpz_fdiv_q(lo.v, a, b);
    mpz_add_ui(hi.v, lo.v, 1);
    mpz_mul(t.v, lo.v, b);
    if (mpz_cmp(t.v, a) == 0) { mpz_set(out, lo.v); return; }
    // the sign of 2a - (2lo + 1)b, times the sign of b
    mpz_mul_2exp(t.v, lo.v, 1);
    mpz_add_ui(t.v, t.v, 1);
    mpz_mul(t.v, t.v, b);
    mpz_mul_2exp(u.v, a, 1);
    mpz_sub(u.v, u.v, t.v);
    int c = mpz_sgn(u.v) * mpz_sgn(b);
    mpz_srcptr towardZero = mpz_sgn(lo.v) >= 0 ? lo.v : hi.v, awayFromZero = mpz_sgn(lo.v) >= 0 ? hi.v : lo.v;
    switch (mode)
    {
    case RoundingMode::Floor: mpz_set(out, lo.v); return;
    case RoundingMode::Ceiling: mpz_set(out, hi.v); return;
    case RoundingMode::Down: mpz_set(out, towardZero); return;
    case RoundingMode::Up: mpz_set(out, awayFromZero); return;
    default:
        if (c != 0) { mpz_set(out, c > 0 ? hi.v : lo.v); return; }
        if (mode == RoundingMode::HalfUp) mpz_set(out, awayFromZero);
        else if (mode == RoundingMode::HalfDown) mpz_set(out, towardZero);
        else mpz_set(out, mpz_even_p(lo.v) ? lo.v : hi.v);
    }
}

void RoundingAgainstGmp()
{
    using namespace fullnumerics;
    const RoundingMode modes[] = {RoundingMode::HalfEven, RoundingMode::HalfUp, RoundingMode::HalfDown, RoundingMode::Down,
                                  RoundingMode::Up, RoundingMode::Floor, RoundingMode::Ceiling};
    auto checkDivide = [&](const FullInt& a, const FullInt& b) {
        Mpz ma, mb, want;
        ToMpz(a, ma.v);
        ToMpz(b, mb.v);
        for (RoundingMode mode : modes)
        {
            RoundedReference(want.v, ma.v, mb.v, mode);
            CHECK(Same(Divide(a, b, mode), want.v), "Divide rounded");
            FullInt x = a, y = b;
            Divide(x, x, y, mode);
            CHECK(Same(x, want.v), "Divide rounded into the dividend");
            x = a;
            Divide(y, x, y, mode);
            CHECK(Same(y, want.v), "Divide rounded into the divisor");
        }
    };
    for (int i = 0; i < 1200; i++)
    {
        FullInt a = RandomValue(1 + (int)(rng() % (i % 50 == 0 ? 200 : 6)));
        FullInt b = RandomValue(1 + (int)(rng() % (i % 3 == 0 ? 1 : 5)));
        if (b.IsZero()) b = FullInt(3);
        checkDivide(a, b);
        checkDivide(a * b, b);
        FullInt b2 = b * 2;
        checkDivide(b2 * a + b, b2);   // ties
        checkDivide(b2 * a - b, b2);
    }
    for (int a = -7; a <= 7; a++)
        for (int b : {-4, -2, -1, 1, 2, 4}) checkDivide(FullInt(a), FullInt(b));

    int ks[80];
    for (int i = 0; i < 70; i++) ks[i] = i;
    const int far[] = {100, 500, 1023, 1024, 1100, 2000, 57, 38, 39, 40};
    for (int i = 0; i < 10; i++) ks[70 + i] = far[i];
    for (int k : ks)
    {
        FullInt p = Pow(FullInt(10), k);
        Mpz mp;
        ToMpz(p, mp.v);
        for (int i = 0; i < (k < 70 ? 30 : 6); i++)
        {
            FullInt v = RandomValue(1 + (int)(rng() % (i % 10 == 0 ? 60 : 4)));
            if (i == 1) v = FullInt(0);
            if (i == 2) v = p * 7 + p / 2;
            if (i == 3) v = -(p * 8 + p / 2);
            if (i == 4) v = p - 1;
            Mpz mv, want, q, r;
            ToMpz(v, mv.v);
            mpz_mul(want.v, mv.v, mp.v);
            CHECK(Same(MultiplyByPow10(v, k), want.v), "MultiplyByPow10");
            FullInt x = v;
            MultiplyByPow10(x, x, k);
            CHECK(Same(x, want.v), "MultiplyByPow10 in place");
            for (RoundingMode mode : modes)
            {
                RoundedReference(want.v, mv.v, mp.v, mode);
                CHECK(Same(DivideByPow10(v, k, mode), want.v), "DivideByPow10");
                x = v;
                DivideByPow10(x, x, k, mode);
                CHECK(Same(x, want.v), "DivideByPow10 in place");
            }
            if (i == 0 && (k == 20 || k == 64 || k == 1023 || k == 1024 || k == 1025))   // the 5^k caches' edges: short, long, negative, zero, in place
                for (int words : {1, 2, 40, 1000})
                {
                    FullInt w = RandomValue(words);
                    for (const FullInt& y : {w, -w, FullInt(0)})
                    {
                        Mpz my, wy;
                        ToMpz(y, my.v);
                        mpz_mul(wy.v, my.v, mp.v);
                        CHECK(Same(MultiplyByPow10(y, k), wy.v), "MultiplyByPow10 edges");
                        FullInt z = y;
                        MultiplyByPow10(z, z, k);
                        CHECK(Same(z, wy.v), "MultiplyByPow10 edges in place");
                    }
                }
            if (k < 400)   // the binary scaling the same way: against the rounded division by 2^k
            {
                FullInt p2 = FullInt(1) << k;
                Mpz m2;
                ToMpz(p2, m2.v);
                for (RoundingMode mode : modes)
                {
                    RoundedReference(want.v, mv.v, m2.v, mode);
                    CHECK(Same(DivideByPow2(v, k, mode), want.v), "DivideByPow2");
                    x = v;
                    DivideByPow2(x, x, k, mode);
                    CHECK(Same(x, want.v), "DivideByPow2 in place");
                }
                FullInt t = p2 * 5 + (p2 >> 1);   // a tie (k > 0), and its negative
                for (const FullInt& tv : {t, -t})
                {
                    Mpz mt;
                    ToMpz(tv, mt.v);
                    for (RoundingMode mode : modes)
                    {
                        RoundedReference(want.v, mt.v, m2.v, mode);
                        CHECK(Same(DivideByPow2(tv, k, mode), want.v), "DivideByPow2 tie");
                    }
                }
            }
            mpz_tdiv_qr(q.v, r.v, mv.v, mp.v);
            FullInt fr, fq = DivRemByPow10(v, k, fr);
            CHECK(Same(fq, q.v) && Same(fr, r.v), "DivRemByPow10");
            FullInt a = v, b(9);
            DivRemByPow10(a, b, a, k);
            CHECK(Same(a, q.v) && Same(b, r.v), "DivRemByPow10 q into value");
            a = v;
            b = FullInt(9);
            DivRemByPow10(b, a, a, k);
            CHECK(Same(b, q.v) && Same(a, r.v), "DivRemByPow10 r into value");
        }
    }
    // around the bit-length shortcut (quotient 0 below half of 10^k): half of 10^k and 2^b - 1
    // for b near k·log2 10, against GMP
    for (int k : {20, 21, 39, 40, 41, 100, 1023, 1024, 1100, 2000})
    {
        FullInt p = Pow(FullInt(10), k), half = p >> 1;
        Mpz mp;
        ToMpz(p, mp.v);
        std::vector<FullInt> vs = {half - 1, half, half + 1, p - 1, p};
        int c = (int)std::floor(k * 3.321928094887362);
        for (int b = c - 3; b <= c + 2; b++) vs.push_back((FullInt(1) << b) - 1);
        size_t n = vs.size();
        for (size_t j = 0; j < n; j++) vs.push_back(-vs[j]);
        for (const FullInt& v : vs)
        {
            Mpz mv, want, q, r;
            ToMpz(v, mv.v);
            for (RoundingMode mode : modes)
            {
                RoundedReference(want.v, mv.v, mp.v, mode);
                CHECK(Same(DivideByPow10(v, k, mode), want.v), "DivideByPow10 near the shortcut");
            }
            mpz_tdiv_qr(q.v, r.v, mv.v, mp.v);
            FullInt fr, fq = DivRemByPow10(v, k, fr);
            CHECK(Same(fq, q.v) && Same(fr, r.v), "DivRemByPow10 near the shortcut");
        }
    }
    // a huge exponent answers at once (no 10^k is built)
    for (RoundingMode mode : modes)
    {
        FullInt want = (mode == RoundingMode::Up || mode == RoundingMode::Ceiling) ? FullInt(1) : FullInt(0);
        CHECK(DivideByPow10(FullInt(5), INT32_MAX, mode) == want, "DivideByPow10 huge exponent");
        FullInt wantNeg = (mode == RoundingMode::Up || mode == RoundingMode::Floor) ? FullInt(-1) : FullInt(0);
        CHECK(DivideByPow10(FullInt(-5), INT32_MAX, mode) == wantNeg, "DivideByPow10 huge exponent, negative");
    }
    {
        FullInt r, q = DivRemByPow10(FullInt(-12345), INT32_MAX, r);
        CHECK(q.IsZero() && r == FullInt(-12345), "DivRemByPow10 huge exponent");
        CHECK(DivideByPow10(FullInt(0), INT32_MAX, RoundingMode::Up).IsZero(), "DivideByPow10 zero, huge exponent");
    }
    bool threw = false;
    try { (void)MultiplyByPow10(FullInt(1), -1); } catch (const std::out_of_range&) { threw = true; }
    CHECK(threw, "MultiplyByPow10 negative exponent");
    threw = false;
    try { (void)DivideByPow10(FullInt(1), 2, static_cast<RoundingMode>(7)); } catch (const std::invalid_argument&) { threw = true; }
    CHECK(threw, "DivideByPow10 mode out of range");
    threw = false;
    try { (void)Divide(FullInt(1), FullInt(0), RoundingMode::HalfEven); } catch (const std::domain_error&) { threw = true; }
    CHECK(threw, "Divide rounded by zero");
    threw = false;
    try { FullInt q(1); DivRemByPow10(q, q, FullInt(5), 1); } catch (const std::invalid_argument&) { threw = true; }
    CHECK(threw, "DivRemByPow10 same quotient and remainder");
    CHECK(static_cast<int>(RoundingMode{}) == 0 && FULLINT_VERSION >= FULLINT_MAKE_VERSION(1, 0, 0), "RoundingMode default, FULLINT_VERSION");
}

void SqrtAgainstGmp()
{
    using namespace fullnumerics;
    auto check = [](const FullInt& v) {
        Mpz mv, s, r;
        ToMpz(v, mv.v);
        mpz_sqrtrem(s.v, r.v, mv.v);
        FullInt fr, fs = IntegerSqrtRem(v, fr);
        CHECK(Same(fs, s.v) && Same(fr, r.v), "IntegerSqrtRem");
        CHECK(Same(IntegerSqrt(v), s.v), "IntegerSqrt");
        CHECK(IsPerfectSquare(v) == (mpz_perfect_square_p(mv.v) != 0), "IsPerfectSquare");
    };
    for (int v = 0; v <= 5000; v++) check(FullInt(v));
    for (int i = 0; i < 1500; i++)
    {
        FullInt k = Abs(RandomValue(1 + (int)(rng() % (i < 1300 ? 20 : 400))));
        FullInt k2 = k * k;
        check(k2);
        if (!k2.IsZero()) check(k2 - 1);
        check(k2 + 1);
        check(k2 + (k << 1));
        check(Abs(RandomValue(1 + (int)(rng() % (i < 1300 ? 40 : 800)))));
    }
    for (int b = 1; b <= 1300; b++)
    {
        FullInt p = FullInt(1) << b;
        check(p);
        check(p - 1);
        check(p + 1);
    }
    CHECK(!IsPerfectSquare(FullInt(-4)), "IsPerfectSquare negative");
    bool threw = false;
    try { (void)IntegerSqrt(FullInt(-1)); } catch (const std::out_of_range&) { threw = true; }
    CHECK(threw, "IntegerSqrt negative");
}

void ExtendedGcdAgainstGmp()
{
    using namespace fullnumerics;
    auto check = [](const FullInt& a, const FullInt& b) {
        FullInt x, y, g = ExtendedGcd(a, b, x, y);
        Mpz ma, mb, mg, t;
        ToMpz(a, ma.v);
        ToMpz(b, mb.v);
        mpz_gcd(mg.v, ma.v, mb.v);
        CHECK(Same(g, mg.v), "ExtendedGcd gcd");
        CHECK(a * x + b * y == g, "ExtendedGcd Bezout");
        if (b.IsZero()) CHECK(x == FullInt(a.Sign()) && y.IsZero(), "ExtendedGcd b = 0");
        else
        {
            FullInt m = Abs(b) / g, x2 = x << 1;
            CHECK(x2 > -m && x2 <= m, "ExtendedGcd canonical");
        }
        if (!b.IsZero())
        {
            Mpz inv;
            bool has = mpz_invert(inv.v, ma.v, mb.v) != 0;
            bool one = Abs(b).IsOne();
            FullInt fi;
            bool got = TryModInverse(a, b, fi);
            CHECK(got == (has || one), "TryModInverse exists");
            if (has && !one) CHECK(Same(fi, inv.v), "TryModInverse value");
            if (one) CHECK(fi.IsZero(), "TryModInverse modulo 1");
            if (got) CHECK(ModInverse(a, b) == fi, "ModInverse");
        }
    };
    for (int a = -30; a <= 30; a++)
        for (int b = -30; b <= 30; b++) check(FullInt(a), FullInt(b));
    for (int i = 0; i < 1200; i++)
    {
        int words = i < 1000 ? 12 : 200;
        FullInt a = RandomValue(1 + (int)(rng() % words)), b = RandomValue(1 + (int)(rng() % (i % 4 == 0 ? 1 : words)));
        check(a, b);
        check(b, a);
        FullInt c = RandomValue(1 + (int)(rng() % 3));
        check(a * c, b * c);
    }
    FullInt f0(0), f1(1);
    for (int i = 0; i < 3000; i++)
    {
        FullInt t = f0 + f1;
        f0 = f1;
        f1 = t;
        if (i % 97 == 0) check(f1, f0);
    }
    bool threw = false;
    try { (void)ModInverse(FullInt(2), FullInt(4)); } catch (const std::domain_error&) { threw = true; }
    CHECK(threw, "ModInverse without an inverse");
}

void RootAgainstGmp()
{
    using namespace fullnumerics;
    auto check = [](const FullInt& x, int n) {
        Mpz mx, r, rem;
        ToMpz(x, mx.v);
        mpz_rootrem(r.v, rem.v, mx.v, (unsigned long)n);
        FullInt fr, fs = IntegerRootRem(x, n, fr);
        CHECK(Same(fs, r.v) && Same(fr, rem.v), "IntegerRootRem");
        CHECK(Same(IntegerRoot(x, n), r.v), "IntegerRoot");
    };
    for (int n = 1; n <= 12; n++)
        for (int v = -300; v <= 300; v++)
            if (v >= 0 || n % 2 == 1) check(FullInt(v), n);
    const int degrees[] = {3, 4, 5, 7, 10, 13, 64, 65, 200, 1000};
    for (int i = 0; i < 400; i++)
    {
        FullInt x = RandomValue(1 + (int)(rng() % (i < 350 ? 12 : 120)));
        int n = degrees[i % 10];
        if (x.IsNegative() && n % 2 == 0) x = -x;
        check(x, n);
        FullInt k = Abs(RandomValue(1 + (int)(rng() % 3))) + 2;
        int e = n % 40 + 2;
        FullInt p = Pow(k, e);
        check(p, e);
        check(p - 1, e);
        CHECK(IsPerfectPower(p), "IsPerfectPower of a power");
    }
    // long roots next to exact powers: each level of the precision doubling
    const int near[] = {3, 3, 4, 5, 7, 17};
    for (int i = 0; i < 240; i++)
    {
        int n = near[i % 6];
        FullInt k = Abs(RandomValue(1 + i % 60)) + 2;
        FullInt p = Pow(k, n);
        for (const FullInt& x : {p - 1, p, p + 1, p + k, p - k, p + Abs(RandomValue(2)) % (FullInt(n) * Pow(k, n - 1))})
        {
            check(x, n);
            if (n % 2) check(-x, n);
        }
    }
    for (int v = -40000; v <= 40000; v++)
    {
        Mpz mv;
        mpz_set_si(mv.v, v);
        CHECK(IsPerfectPower(FullInt(v)) == (mpz_perfect_power_p(mv.v) != 0), "IsPerfectPower small");
    }
    for (int i = 0; i < 300; i++)
    {
        FullInt x = RandomValue(1 + (int)(rng() % 20));
        Mpz mv;
        ToMpz(x, mv.v);
        CHECK(IsPerfectPower(x) == (mpz_perfect_power_p(mv.v) != 0), "IsPerfectPower random");
        FullInt c = Pow(Abs(x) + 2, 3);
        CHECK(IsPerfectPower(-c), "IsPerfectPower negative cube");
    }
}

void PrimesAgainstGmp()
{
    using namespace fullnumerics;
    for (int n = 1; n < 400; n += 2)
        for (int a = -300; a <= 300; a++)
        {
            Mpz ma, mn;
            mpz_set_si(ma.v, a);
            mpz_set_si(mn.v, n);
            CHECK(JacobiSymbol(FullInt(a), FullInt(n)) == mpz_jacobi(ma.v, mn.v), "JacobiSymbol small");
        }
    for (int i = 0; i < 600; i++)
    {
        FullInt a = RandomValue(1 + (int)(rng() % 30)), n = Abs(RandomValue(1 + (int)(rng() % 20))) | FullInt(1);
        Mpz ma, mn;
        ToMpz(a, ma.v);
        ToMpz(n, mn.v);
        CHECK(JacobiSymbol(a, n) == mpz_jacobi(ma.v, mn.v), "JacobiSymbol random");
    }
    // the Lehmer steps: long operands of every shape - consecutive Fibonacci numbers (all quotients
    // 1), common factors, n - 1, powers of 2, x ≡ 2 mod 4, a short x under a long n
    auto jacobi = [](const FullInt& a, const FullInt& n, const char* what)
    {
        Mpz ma, mn;
        ToMpz(a, ma.v);
        ToMpz(n, mn.v);
        CHECK(JacobiSymbol(a, n) == mpz_jacobi(ma.v, mn.v), what);
    };
    int savedEuclid = JacobiEuclidFrom, savedDouble = JacobiDoubleFrom;
    for (int way = 0; way < 3; way++)   // along Euclid's sequence in two halves, in one; the linear steps
    {
    JacobiEuclidFrom = way < 2 ? 2 : 1 << 30;
    JacobiDoubleFrom = way == 0 ? 3 : 1 << 30;
    FullInt f0(1), f1(2);
    for (int i = 0; i < 2500; i++)
    {
        FullInt f2 = f0 + f1;
        f0 = f1;
        f1 = f2;
        if (i % 5 == 0)
        {
            jacobi(f0, f1 | FullInt(1), "JacobiSymbol Fibonacci");
            jacobi(f0 << 3, f1 | FullInt(1), "JacobiSymbol Fibonacci 8x");
            jacobi(f0 << 1, f1 | FullInt(1), "JacobiSymbol Fibonacci 2x");
        }
    }
    for (int i = 0; i < 1500; i++)
    {
        int w = 2 + (int)(rng() % 40);
        FullInt n = Abs(RandomValue(w)) | FullInt(1), k = Abs(RandomValue(1 + (int)(rng() % 3))) | FullInt(1);
        jacobi(RandomValue(1 + (int)(rng() % 45)), n, "JacobiSymbol long");
        jacobi(Abs(RandomValue(w / 2 + 1)) * k, (Abs(RandomValue(w / 2 + 1)) | FullInt(1)) * k, "JacobiSymbol common factor");
        jacobi(n - FullInt(1), n, "JacobiSymbol n - 1");
        jacobi(FullInt(1) << (int)(rng() % 2600), n, "JacobiSymbol power of 2");
        jacobi((Abs(RandomValue(w)) % n) * FullInt(2) % n, n, "JacobiSymbol even");
        jacobi(Abs(RandomValue(1)), n, "JacobiSymbol short x");
        jacobi(((n >> 1) | FullInt(3)) - FullInt(1), n, "JacobiSymbol 2 mod 4");
    }
    for (int i = 0; i < 600; i++)
    {
        // just over 128 bits (the second half's window nearly the whole numbers)
        FullInt top = FullInt(1) << (128 + (int)(rng() % 8));
        FullInt n = (top + Abs(RandomValue(2))) | FullInt(1);
        jacobi((top >> (int)(rng() % 3)) + Abs(RandomValue(2)), n, "JacobiSymbol 129 bits");
        jacobi(Abs(RandomValue(3)) % n, n, "JacobiSymbol 129 bits, x mod n");
        FullInt n2 = Abs(RandomValue(2)) | FullInt(1);
        jacobi(Abs(RandomValue(2)), n2, "JacobiSymbol two words");
        jacobi(Abs(RandomValue(1)) << (int)(rng() % 64), n2, "JacobiSymbol two words, x even");
    }
    }
    JacobiEuclidFrom = savedEuclid;
    JacobiDoubleFrom = savedDouble;
    for (int v = 0; v < 300000; v++)
    {
        Mpz mv;
        mpz_set_si(mv.v, v);
        CHECK(IsProbablePrime(FullInt(v)) == (mpz_probab_prime_p(mv.v, 30) != 0), "IsProbablePrime small");
    }
    for (int i = 0; i < 2000; i++)
    {
        FullInt v = Abs(RandomValue(1 + (int)(rng() % (i < 1500 ? 4 : 24)))) | FullInt(1);
        Mpz mv;
        ToMpz(v, mv.v);
        bool want = mpz_probab_prime_p(mv.v, 30) != 0;
        CHECK(IsProbablePrime(v) == want, "IsProbablePrime random");
        if (i % 10 == 0)
        {
            Mpz next;
            mpz_nextprime(next.v, mv.v);
            CHECK(Same(NextProbablePrime(v), next.v), "NextProbablePrime");
        }
    }
    for (int e : {61, 89, 107, 127, 521, 607, 1279}) CHECK(IsProbablePrime((FullInt(1) << e) - 1, 5), "Mersenne prime");
    for (int e : {67, 257, 1031}) CHECK(!IsProbablePrime((FullInt(1) << e) - 1), "Mersenne composite");
    for (int64_t v : {2047LL, 3277LL, 4033LL, 5459LL, 5777LL, 10877LL, 561LL, 1105LL, 825265LL, 3215031751LL})
        CHECK(!IsProbablePrime(FullInt(v)), "pseudoprime");
    CHECK(!IsProbablePrime(FullInt::Parse("318665857834031151167461")), "a strong pseudoprime to the bases 2 to 37 (two words)");
    for (int n = 0; n <= 1500; n += (n < 300 ? 1 : 37))
    {
        Mpz f;
        mpz_fac_ui(f.v, (unsigned long)n);
        CHECK(Same(Factorial(n), f.v), "Factorial");
    }
    for (int n = 0; n <= 120; n++)
        for (int k = -1; k <= n + 1; k++)
        {
            Mpz b;
            if (k >= 0) mpz_bin_uiui(b.v, (unsigned long)n, (unsigned long)k);
            else mpz_set_ui(b.v, 0);
            CHECK(Same(Binomial(FullInt(n), k), b.v), "Binomial");
        }
    FullInt big = (FullInt(1) << 200) + 12345;
    Mpz mbig;
    ToMpz(big, mbig.v);
    for (int k = 0; k <= 40; k++)
    {
        Mpz b;
        mpz_bin_ui(b.v, mbig.v, (unsigned long)k);
        CHECK(Same(Binomial(big, k), b.v), "Binomial big n");
    }
}

void DecimalDigitsAgainstGmp()
{
    using namespace fullnumerics;
    auto check = [](const FullInt& x) {
        Mpz m;
        ToMpz(x, m.v);
        mpz_abs(m.v, m.v);
        std::vector<char> buf(mpz_sizeinbase(m.v, 10) + 2);
        mpz_get_str(buf.data(), 10, m.v);
        CHECK(x.GetDecimalDigitCount() == (int64_t)std::strlen(buf.data()), "GetDecimalDigitCount");
    };
    check(FullInt(0));
    FullInt p(1);
    for (int k = 0; k <= 2100; k++, p = p * 10)   // around every power of 10: the exact comparison, cached and not
    {
        CHECK(p.GetDecimalDigitCount() == k + 1, "10^k");
        CHECK((-p).GetDecimalDigitCount() == k + 1, "-10^k");
        check(p + 1);
        if (k > 0) CHECK((p - 1).GetDecimalDigitCount() == k, "10^k - 1");
    }
    for (int b = 1; b <= 4200; b++)   // around every power of 2
    {
        FullInt q = FullInt(1) << b;
        check(q);
        check(q - 1);
        check(q + 1);
    }
    for (int i = 0; i < 3000; i++) check(RandomValue(1 + (int)(rng() % (i < 2500 ? 40 : 600))));
}

void WordOpsAgainstGmp()
{
    using namespace fullnumerics;
    auto expect = [](const FullInt& got, mpz_srcptr want, const char* what) { CHECK(Same(got, want), what); };
    for (int i = 0; i < 600; i++)
    {
        int wa = 1 + (int)(rng() % (i % 40 == 0 ? 300 : 12)), wb = 1 + (int)(rng() % std::max(1, wa / (1 + i % 3)));
        FullInt a = i == 0 ? FullInt(0) : RandomValue(wa), b = RandomValue(wb);
        if (b.IsZero()) b = FullInt(7);
        Mpz ma, mb, q, r;
        ToMpz(a, ma.v);
        ToMpz(b, mb.v);
        mpz_tdiv_qr(q.v, r.v, ma.v, mb.v);

        FullInt fq, fr;
        DivRem(fq, fr, a, b);
        expect(fq, q.v, "DivRem q");
        expect(fr, r.v, "DivRem r");
        FullInt x = a, y = b;
        DivRem(x, y, x, y);
        expect(x, q.v, "q into a");
        expect(y, r.v, "r into b");
        x = a; y = b;
        DivRem(y, x, x, y);
        expect(y, q.v, "q into b");
        expect(x, r.v, "r into a");

        uint64_t w = (uint64_t)rng() << 32 | (uint32_t)rng();
        if (i % 4 == 1) w >>= rng() % 64;
        if (i % 4 == 2) w = 1 + rng() % 20;
        if (w == 0) w = 3;
        Mpz p, qw;
        mpz_set_ui(p.v, 0);
        mpz_import(qw.v, 1, 1, 8, 0, 0, &w);   // w as an mpz (unsigned long may be 32 bits)
        mpz_mul(p.v, ma.v, qw.v);
        FullInt fp;
        Multiply(fp, a, w);
        expect(fp, p.v, "a * w");
        x = a;
        Multiply(x, x, w);
        expect(x, p.v, "a *= w");
        Mpz wq, wr;
        mpz_tdiv_qr(wq.v, wr.v, ma.v, qw.v);
        mpz_abs(wr.v, wr.v);
        uint64_t got = DivRem(&fq, a, w);
        expect(fq, wq.v, "a / w");
        FullInt rr(got);
        expect(rr, wr.v, "|a mod w|");
        CHECK(DivRem(nullptr, a, w) == got, "the remainder alone");
        x = a;
        DivRem(&x, x, w);
        expect(x, wq.v, "a /= w");
    }
    // the remainder alone at every length the folding takes (and around its divisor bound), the
    // stack scratch and the plain loop beyond it
    for (size_t n : { 3, 4, 15, 16, 17, 18, 19, 20, 33, 80, 255, 256, 257, 400 })
        for (uint64_t w : { 3ull, 0xFFFFFFF1ull, (1ull << 61) - 1, 1ull << 61, (1ull << 61) + 1, ~0ull, 0x8000000000000000ull })
        {
            FullInt a = RandomValue((int)n);
            Mpz ma, mw, q, r;
            ToMpz(a, ma.v);
            mpz_import(mw.v, 1, 1, 8, 0, 0, &w);
            mpz_tdiv_qr(q.v, r.v, ma.v, mw.v);
            mpz_abs(r.v, r.v);
            FullInt rr(DivRem(nullptr, a, w));
            CHECK(Same(rr, r.v), "the remainder alone");
        }
    FullInt z;
    Multiply(z, FullInt(-5), 0);
    CHECK(z.IsZero() && !z.IsNegative(), "-5 * 0");
    Multiply(z, FullInt(6), -7);
    CHECK(z == FullInt(-42), "a signed factor");
    bool threw = false;
    try { (void)DivRem(&z, FullInt(5), -3); } catch (const std::out_of_range&) { threw = true; }
    CHECK(threw, "a negative divisor");
    threw = false;
    try { (void)DivRem(nullptr, FullInt(5), 0); } catch (const std::domain_error&) { threw = true; }
    CHECK(threw, "divisor 0");
    threw = false;
    try { DivRem(z, z, FullInt(5), FullInt(3)); } catch (const std::invalid_argument&) { threw = true; }
    CHECK(threw, "the same quotient and remainder");
}

void ParityHelpers()
{
    using namespace fullnumerics;
    const long long v[] = { 0, 1, -1, 2, -2, 5, -5, 255, -256, 1LL << 40, -(1LL << 40) };
    for (long long x : v)
        for (long long y : v)
        {
            FullInt fx(x), fy(y);
            CHECK(Max(fx, fy) == FullInt(std::max(x, y)), "Max");
            CHECK(Min(fx, fy) == FullInt(std::min(x, y)), "Min");
            long long lo = std::min(x, y), hi = std::max(x, y);
            for (long long t : { lo - 1, lo, hi, hi + 1, (lo + hi) / 2 })
                CHECK(Clamp(FullInt(t), FullInt(lo), FullInt(hi)) == FullInt(std::clamp(t, lo, hi)), "Clamp");
            long long ax = x < 0 ? -x : x, ay = y < 0 ? -y : y;
            CHECK(CopySign(fx, fy) == FullInt(y < 0 ? -ax : ax), "CopySign");
            long long mx = ax > ay ? x : ay > ax ? y : (x >= 0 ? x : y);
            long long mn = ax < ay ? x : ay < ax ? y : (x < 0 ? x : y);
            CHECK(MaxMagnitude(fx, fy) == FullInt(mx), "MaxMagnitude");
            CHECK(MinMagnitude(fx, fy) == FullInt(mn), "MinMagnitude");
        }
    bool threw = false;
    try { (void)Clamp(FullInt(1), FullInt(5), FullInt(4)); } catch (const std::invalid_argument&) { threw = true; }
    CHECK(threw, "Clamp min > max");
    for (long long x : { 1LL, 2LL, 10LL, 1000LL, 123456789LL, 1LL << 50 })
    {
        CHECK(std::fabs(Log(FullInt(x)) - std::log((double)x)) <= 1e-12 * std::max(1.0, std::log((double)x)), "Log");
        CHECK(std::fabs(Log10(FullInt(x)) - std::log10((double)x)) <= 1e-12 * std::max(1.0, std::log10((double)x)), "Log10");
    }
    FullInt big = Pow(FullInt(3), 5000);
    CHECK(std::fabs(Log(big) - 5000 * std::log(3.0)) <= 1e-9 * 5000 * std::log(3.0), "Log(3^5000)");
    CHECK(std::isnan(Log(FullInt(-1))) && std::isinf(Log(FullInt(0))) && Log(FullInt(0)) < 0, "Log special");
    for (int k = 0; k <= 3000; k++) CHECK(Log(FullInt(1) << k, 2.0) == (double)k, "Log(2^k, 2) exact");
    for (int j : {0, 1, 5, 63, 64, 65, 200})
        for (int e : {0, 1, 2, 3, 7, 30})
            for (int sign : {1, -1})
            {
                FullInt b = FullInt(1) << j, want(1);
                if (sign < 0) b = -b;
                for (int i = 0; i < e; i++) want = want * b;
                CHECK(Pow(b, e) == want, "Pow of a power of two");
            }
    CHECK(Pow(FullInt(2), INT32_MAX).GetBitLength() == int64_t(INT32_MAX) + 1, "2^INT32_MAX");
    {
        bool threw = false;
        try { (void)Pow(FullInt(4), INT32_MAX); } catch (const std::overflow_error&) { threw = true; }
        CHECK(threw, "4^INT32_MAX overflows");
    }
    CHECK(std::isnan(Log(FullInt(5), 1.0)) && Log(FullInt(1), std::numeric_limits<double>::infinity()) == 0.0, "Log base special");
    CHECK(Log2(FullInt(1000)) == 9 && Log2(FullInt(0)) == 0 && Log2(Pow(FullInt(2), 300)) == 300, "Log2");
    CHECK(FullInt(1).IsPowerOfTwo() && Pow(FullInt(2), 200).IsPowerOfTwo() && !FullInt(0).IsPowerOfTwo()
          && !FullInt(-4).IsPowerOfTwo() && !(Pow(FullInt(2), 200) + FullInt(1)).IsPowerOfTwo(), "IsPowerOfTwo");
    threw = false;
    try { (void)IntegerSqrt(FullInt(-1)); } catch (const std::out_of_range&) { threw = true; }
    CHECK(threw, "IntegerSqrt of a negative value");
    threw = false;
    try { (void)ModPow(FullInt(2), FullInt(3), FullInt(0)); } catch (const std::domain_error&) { threw = true; }
    CHECK(threw, "ModPow modulus 0");
}

void EdgeCases()
{
    CHECK(FullInt() == FullInt(0) && !FullInt().IsNegative(), "zero");
    CHECK(FullInt::Parse("-0") == FullInt(0) && !FullInt::Parse("-0").IsNegative(), "-0 is zero");
    CHECK((FullInt(5) - FullInt(5)).IsNegative() == false, "5 - 5 not negative");
    CHECK((FullInt(-3) * FullInt(0)).IsNegative() == false, "-3 * 0 not negative");
    CHECK(FullInt(INT64_MIN).ToString() == "-9223372036854775808", "INT64_MIN");
    CHECK(FullInt(UINT64_MAX).ToString() == "18446744073709551615", "UINT64_MAX");
    {
        bool threw = false;   // decimal only, as C# Parse: hexadecimal through Parse(text, 16)
        try { (void)FullInt::Parse("0x1F"); } catch (const std::invalid_argument&) { threw = true; }
        CHECK(threw && FullInt::Parse("1f", 16) == FullInt(31) && FullInt::Parse("-1F", 16) == FullInt(-31), "no 0x prefix");
    }
    CHECK(FullInt::Parse("017") == FullInt(17) && FullInt::Parse("-08") == FullInt(-8), "leading zeros: decimal, no octal");

    bool threw = false;
    try { (void)(FullInt(1) / FullInt(0)); } catch (const std::domain_error&) { threw = true; }
    CHECK(threw, "division by zero throws");
    threw = false;
    try { (void)FullInt::Parse("12a"); } catch (const std::invalid_argument&) { threw = true; }
    CHECK(threw, "bad digit throws");
    threw = false;
    try { (void)Pow(FullInt(2), -1); } catch (const std::out_of_range&) { threw = true; }
    CHECK(threw, "negative exponent throws");

    // copy / move / self-assignment, inline and heap
    for (int words : { 1, 4, 5, 40 })
    {
        FullInt a = RandomValue(words);
        FullInt b(a);
        CHECK(a == b, "copy");
        FullInt c(std::move(b));
        CHECK(c == a && b == FullInt(0), "move");
        c = c;
        CHECK(c == a, "self copy-assign");
        FullInt d = RandomValue(70);
        d = a;
        CHECK(d == a, "copy-assign over heap");
        d = std::move(c);
        CHECK(d == a, "move-assign");
        FullInt bytes = FullInt::FromBytes(std::span<const uint8_t>((const uint8_t*)a.Words().data(), 0), false);
        CHECK(bytes == FullInt(0), "FromBytes empty");
    }
    {
        uint8_t le[] = { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09 };
        CHECK((-FullInt::FromBytes(le, true)).ToString(16) == "-90807060504030201", "FromBytes");
    }

    Mpz e;
    for (int p : { 0, 1, 2, 7, 64, 100 })
    {
        mpz_ui_pow_ui(e.v, 3, p);
        CHECK(Same(Pow(FullInt(3), p), e.v), "pow 3^" + std::to_string(p));
        mpz_set_si(e.v, -7);
        mpz_pow_ui(e.v, e.v, p);
        CHECK(Same(Pow(FullInt(-7), p), e.v), "pow -7^" + std::to_string(p));
    }
}

// the multiplication dispatcher with small thresholds, so every level runs on small sizes
void MultiplyThresholds()
{
    for (int round = 0; round < 1500; round++)
    {
        int la = 1 + (int)(rng() % 120), lb = 1 + (int)(rng() % 120);
        if (round % 50 == 0) { la = 300 + (int)(rng() % 900); lb = 300 + (int)(rng() % 900); }
        FullInt a = RandomValue(la), b = RandomValue(lb);
        std::vector<uint64_t> r(a.Length() + b.Length());
        int threshold = 2 + (int)(rng() % 10), toom3 = 3 + (int)(rng() % 20);
        int toom4 = rng() % 3 == 0 ? 1 << 30 : 4 + (int)(rng() % 40);   // Toom-4 levels too
        int toom6 = rng() % 3 == 0 ? 1 << 30 : 6 + (int)(rng() % 60);   // Toom-6 levels too (from 36 words)
        int toom8 = rng() % 3 == 0 ? 1 << 30 : 8 + (int)(rng() % 100);  // Toom-8 levels too (from 64 words)
        fullnumerics::Karatsuba::Multiply(a.Words(), b.Words(), r, threshold, toom3, toom4, toom6, toom8, fullnumerics::Karatsuba::FftThreshold);
        Mpz ma, mb, e, got;
        ToMpz(Abs(a), ma.v);
        ToMpz(Abs(b), mb.v);
        mpz_mul(e.v, ma.v, mb.v);
        mpz_import(got.v, r.size(), 1, sizeof(uint64_t), 0, 0, r.data());
        CHECK(mpz_cmp(e.v, got.v) == 0, "Karatsuba thresholds " + std::to_string(threshold) + "/" + std::to_string(toom3) + "/" +
                                            std::to_string(toom4) + "/" + std::to_string(toom6) + "/" + std::to_string(toom8) + " " + std::to_string(la) + "x" + std::to_string(lb));
    }
}

// the Schönhage–Strassen FFT with forced K = 2^k on small and unbalanced numbers, and the
// dispatcher with small FFT thresholds (the pointwise products recurse), against GMP
void FftProducts()
{
    for (int round = 0; round < 800; round++)
    {
        int la = 1 + (int)(rng() % (round % 10 == 0 ? 400 : 60)), lb = 1 + (int)(rng() % (round % 10 == 0 ? 400 : 60));
        FullInt a = RandomValue(la), b = RandomValue(lb);
        std::vector<uint64_t> r(a.Length() + b.Length());
        int k = 1 + (int)(rng() % 9);
        fullnumerics::Karatsuba::FftMultiply(a.Words(), b.Words(), r, k);
        Mpz ma, mb, e, got;
        ToMpz(Abs(a), ma.v);
        ToMpz(Abs(b), mb.v);
        mpz_mul(e.v, ma.v, mb.v);
        mpz_import(got.v, r.size(), 1, sizeof(uint64_t), 0, 0, r.data());
        CHECK(mpz_cmp(e.v, got.v) == 0, "FFT k=" + std::to_string(k) + " " + std::to_string(la) + "x" + std::to_string(lb));
    }
    for (int round = 0; round < 12; round++)
    {
        int la = 100 + (int)(rng() % 600), lb = 100 + (int)(rng() % 600);
        FullInt a = RandomValue(la), b = RandomValue(lb);
        std::vector<uint64_t> r(a.Length() + b.Length());
        int fft = round % 3 == 0 ? 24 : round % 3 == 1 ? 48 : 100;
        fullnumerics::Karatsuba::Multiply(a.Words(), b.Words(), r, 8, 24, 48, fft);
        Mpz ma, mb, e, got;
        ToMpz(Abs(a), ma.v);
        ToMpz(Abs(b), mb.v);
        mpz_mul(e.v, ma.v, mb.v);
        mpz_import(got.v, r.size(), 1, sizeof(uint64_t), 0, 0, r.data());
        CHECK(mpz_cmp(e.v, got.v) == 0, "FFT threshold " + std::to_string(fft) + " " + std::to_string(la) + "x" + std::to_string(lb));
    }
}

// Burnikel–Ziegler with small thresholds (deep recursion on small numbers), against GMP;
// the shapes hit the Q̂ = β^k - 1 branch (b copied into the top of a, all ones) and divisors
// with small top words (large normalization shifts)
void DivideThresholds()
{
    for (int round = 0; round < 1500; round++)
    {
        int threshold = 2 + (int)(rng() % 32);
        int lb = 1 + (int)(rng() % 120), la = lb + (int)(rng() % 160);
        std::vector<uint64_t> a(la), b(lb);
        for (auto& x : a) x = rng();
        for (auto& x : b) x = rng();
        int shape = (int)(rng() % 5);
        if (shape == 0) { std::fill(a.begin(), a.end(), ~0ull); std::fill(b.begin(), b.end(), ~0ull); }
        if (shape == 1) b[0] = 1 + rng() % 15;
        if (shape == 2) std::copy(b.begin(), b.end(), a.begin());
        if (a[0] == 0) a[0] = 1;
        if (b[0] == 0) b[0] = 1;

        std::vector<uint64_t> q(la - lb + 1, 0xDEADBEEFDEADBEEFull), r(lb + 2, 0xDEADBEEFDEADBEEFull);
        fullnumerics::BurnikelZiegler::DivRem(a, b, q, r, threshold);

        Mpz ma, mb, eq, er, gq, gr;
        mpz_import(ma.v, a.size(), 1, 8, 0, 0, a.data());
        mpz_import(mb.v, b.size(), 1, 8, 0, 0, b.data());
        mpz_tdiv_qr(eq.v, er.v, ma.v, mb.v);
        mpz_import(gq.v, q.size(), 1, 8, 0, 0, q.data());
        mpz_import(gr.v, r.size(), 1, 8, 0, 0, r.data());
        CHECK(mpz_cmp(eq.v, gq.v) == 0 && mpz_cmp(er.v, gr.v) == 0,
              "Burnikel–Ziegler threshold " + std::to_string(threshold) + " " + std::to_string(la) + "/" + std::to_string(lb));
    }
}

// squares (the same words as both operands): the square kernel, Karatsuba / Toom-3 / 4 / 6 with
// one evaluation, the FFT with one transform; small thresholds put every level on small
// numbers; all-ones and equal halves; the engine's x * x
void SquaresCheck()
{
    auto shaped = [](size_t n) {
        std::vector<uint64_t> w(n);
        for (auto& x : w) x = rng();
        int shape = (int)(rng() % 5);
        if (shape == 0) std::fill(w.begin(), w.end(), ~0ull);
        if (shape == 1) std::copy(w.begin() + n / 2, w.begin() + n / 2 + n / 2, w.begin());   // equal halves
        return w;
    };
    auto check = [](const std::vector<uint64_t>& a, const std::vector<uint64_t>& r, const std::string& what) {
        Mpz ma, e, got;
        mpz_import(ma.v, a.size(), 1, 8, 0, 0, a.data());
        mpz_mul(e.v, ma.v, ma.v);
        mpz_import(got.v, r.size(), 1, 8, 0, 0, r.data());
        CHECK(mpz_cmp(e.v, got.v) == 0, what + " " + std::to_string(a.size()));
    };
    for (int round = 0; round < 2000; round++)
    {
        size_t n = 1 + rng() % 259;
        auto a = shaped(n);
        std::vector<uint64_t> r(2 * n, 0xDEADBEEFDEADBEEFull);
        int t2 = 2 + (int)(rng() % 18), t3 = 3 + (int)(rng() % 57), t4 = 4 + (int)(rng() % 86), t6 = 6 + (int)(rng() % 114);
        int t8 = 8 + (int)(rng() % 200);
        if (rng() % 3 == 0) t3 = t4 = t6 = t8 = 1 << 30;
        int fft = rng() % 4 == 0 ? 8 + (int)(rng() % 56) : fullnumerics::Karatsuba::FftThreshold;
        fullnumerics::Karatsuba::Multiply(a, a, r, t2, t3, t4, t6, t8, fft);
        check(a, r, "square thresholds " + std::to_string(t2) + "/" + std::to_string(t3) + "/" + std::to_string(t4) + "/" +
                        std::to_string(t6) + "/" + std::to_string(t8) + "/" + std::to_string(fft));
    }
    for (int round = 0; round < 60; round++)
    {
        size_t n = 1 + rng() % 199;
        auto a = shaped(n);
        std::vector<uint64_t> r(2 * n);
        fullnumerics::Karatsuba::FftMultiply(a, a, r, 1 + (int)(rng() % 5));
        check(a, r, "FFT square");
        fullnumerics::FullIntCore::Sqr(a, r);
        check(a, r, "Sqr kernel");
    }
    for (int round = 0; round < 40; round++)
    {
        FullInt x = RandomValue(1 + (int)(rng() % 600));
        FullInt sq = x * x;
        Mpz mx, e, got;
        ToMpz(Abs(x), mx.v);
        mpz_mul(e.v, mx.v, mx.v);
        ToMpz(sq, got.v);
        CHECK(mpz_cmp(e.v, got.v) == 0 && !sq.IsNegative(), "engine x * x");
    }
}

// the NTT product (NttAvx2.asm; x64 with AVX2) against GMP: the smallest transforms to a few
// hundred thousand digits, unbalanced, squares, all-ones and sparse operands; the dispatcher
void NttCheck()
{
    std::vector<uint64_t> probe(2);
    uint64_t one = 1;
    if (!fullnumerics::Karatsuba::NttMultiply(fullnumerics::CSpan(&one, 1), fullnumerics::CSpan(&one, 1), probe)) return;
    auto shaped = [](size_t len) {
        std::vector<uint64_t> v(len);
        int kind = (int)(rng() % 6);
        for (size_t i = 0; i < len; i++) v[i] = kind == 0 ? ~0ull : kind == 1 ? (i % 3 == 0 ? 0 : ~0ull) : rng();
        return v;
    };
    for (int round = 0; round < 700; round++)
    {
        size_t max = round % 50 == 0 ? 40000 : round % 5 == 0 ? 3000 : 70;
        size_t la = 1 + rng() % (max - 1), lb = 1 + rng() % (max - 1);
        auto a = shaped(la);
        auto b = round % 4 == 0 ? a : shaped(lb);
        bool square = round % 4 == 0;
        std::vector<uint64_t> r(a.size() + b.size(), 0xDEADBEEFDEADBEEFull);
        fullnumerics::CSpan sb = square ? fullnumerics::CSpan(a) : fullnumerics::CSpan(b);
        CHECK(fullnumerics::Karatsuba::NttMultiply(a, sb, r), "NttMultiply available");
        Mpz ma, mb, e, got;
        mpz_import(ma.v, a.size(), 1, 8, 0, 0, a.data());
        mpz_import(mb.v, b.size(), 1, 8, 0, 0, b.data());
        mpz_mul(e.v, ma.v, mb.v);
        mpz_import(got.v, r.size(), 1, 8, 0, 0, r.data());
        CHECK(mpz_cmp(e.v, got.v) == 0, "NttMultiply " + std::to_string(a.size()) + "x" + std::to_string(b.size()));
    }
    for (int round = 0; round < 6; round++)
    {
        auto a = shaped(1000 + rng() % 8000);
        auto b = round == 0 ? a : shaped(1000 + rng() % 8000);
        std::vector<uint64_t> r(a.size() + b.size());
        fullnumerics::Karatsuba::Multiply(a, round == 0 ? fullnumerics::CSpan(a) : fullnumerics::CSpan(b), r);
        Mpz ma, mb, e, got;
        mpz_import(ma.v, a.size(), 1, 8, 0, 0, a.data());
        mpz_import(mb.v, b.size(), 1, 8, 0, 0, b.data());
        mpz_mul(e.v, ma.v, mb.v);
        mpz_import(got.v, r.size(), 1, 8, 0, 0, r.data());
        CHECK(mpz_cmp(e.v, got.v) == 0, "Multiply (NTT) " + std::to_string(a.size()) + "x" + std::to_string(b.size()));
    }
}

// the truncated transform (ARM; elsewhere NttMultiply ignores it): 8 and 16 blocks, every j that
// is shorter than the plain lengths forced in turn, products and squares, all-ones operands
void NttTftCheck()
{
    std::vector<uint64_t> probe(2);
    uint64_t one = 1;
    if (!fullnumerics::Karatsuba::NttMultiply(fullnumerics::CSpan(&one, 1), fullnumerics::CSpan(&one, 1), probe)) return;
    int savedT = fullnumerics::Karatsuba::NttTft, savedB = fullnumerics::Karatsuba::NttTftBlocks, savedF = fullnumerics::Karatsuba::NttTftForce;
    fullnumerics::Karatsuba::NttTft = 1;
    for (int round = 0; round < 160; round++)
    {
        fullnumerics::Karatsuba::NttTftBlocks = round % 2 ? 16 : 8;
        fullnumerics::Karatsuba::NttTftForce = round % 3 == 0 ? 0 : 5 + (int)(rng() % 11);
        size_t la = 200 + rng() % (round % 10 == 0 ? 12000 : 2500), lb = round % 4 == 0 ? la : 1 + rng() % (2 * la);
        int kind = (int)(rng() % 4);
        std::vector<uint64_t> a(la), b(lb), r(la + lb, 0xDEADBEEFDEADBEEFull);
        for (auto& x : a) x = kind == 0 ? ~0ull : rng();
        for (auto& x : b) x = kind == 0 ? ~0ull : rng();
        bool square = round % 4 == 0;
        fullnumerics::Karatsuba::NttMultiply(a, square ? fullnumerics::CSpan(a) : fullnumerics::CSpan(b), r);
        Mpz ma, mb, e, got;
        mpz_import(ma.v, la, 1, 8, 0, 0, a.data());
        mpz_import(mb.v, square ? la : lb, 1, 8, 0, 0, square ? a.data() : b.data());
        mpz_mul(e.v, ma.v, mb.v);
        mpz_import(got.v, r.size(), 1, 8, 0, 0, r.data());
        CHECK(mpz_cmp(e.v, got.v) == 0, "NttMultiply (TFT) " + std::to_string(la) + "x" + std::to_string(lb));
    }
    fullnumerics::Karatsuba::NttTft = savedT;
    fullnumerics::Karatsuba::NttTftBlocks = savedB;
    fullnumerics::Karatsuba::NttTftForce = savedF;
}

// the NTT wrap (a·b from the cyclic product on 2^a words and the low short product), forced on
// every platform from small sizes: balanced products and squares (all-ones: q at its bound),
// at the top and under the Toom levels (the NTT threshold out of reach: nested Multiply)
void NttWrapCheck()
{
    std::vector<uint64_t> probe(2);
    uint64_t one = 1;
    if (!fullnumerics::Karatsuba::NttMultiply(fullnumerics::CSpan(&one, 1), fullnumerics::CSpan(&one, 1), probe)) return;
    int savedW = fullnumerics::Karatsuba::NttWrapFrom, savedB = fullnumerics::Karatsuba::NttBalancedFrom;
    int savedN = fullnumerics::Karatsuba::NttThreshold;
    if (savedB == 0) fullnumerics::Karatsuba::NttBalancedFrom = 1 << 20;
    for (int round = 0; round < 240; round++)
    {
        fullnumerics::Karatsuba::NttWrapFrom = 64 << (rng() % 4);
        fullnumerics::Karatsuba::NttThreshold = round % 3 == 2 ? 1 << 30 : savedN;
        size_t mw = (size_t)64 << (rng() % (round % 20 == 0 ? 8 : 6));
        size_t n = round % 3 == 2 ? 2 * mw + rng() % (6 * mw) : mw + 1 + rng() % (mw / 4);
        size_t la = (n + 1) / 2 + rng() % (n / 10 + 1), lb = n - la;
        int kind = (int)(rng() % 5);
        auto fill = [&](size_t len) {
            std::vector<uint64_t> v(len);
            for (size_t i = 0; i < len; i++) v[i] = kind == 0 ? ~0ull : kind == 1 ? (i % 3 == 0 ? 0 : ~0ull) : rng();
            return v;
        };
        bool square = round % 4 == 0;
        if (square) lb = la;
        auto a = fill(la), b = fill(lb);
        std::vector<uint64_t> r(la + lb, 0xDEADBEEFDEADBEEFull);
        fullnumerics::Karatsuba::Multiply(a, square ? fullnumerics::CSpan(a) : fullnumerics::CSpan(b), r);
        Mpz ma, mb, e, got;
        mpz_import(ma.v, la, 1, 8, 0, 0, a.data());
        mpz_import(mb.v, lb, 1, 8, 0, 0, square ? a.data() : b.data());
        mpz_mul(e.v, ma.v, mb.v);
        mpz_import(got.v, r.size(), 1, 8, 0, 0, r.data());
        CHECK(mpz_cmp(e.v, got.v) == 0, "Multiply (NTT wrap) " + std::to_string(la) + "x" + std::to_string(lb));
    }
    fullnumerics::Karatsuba::NttWrapFrom = savedW;
    fullnumerics::Karatsuba::NttBalancedFrom = savedB;
    fullnumerics::Karatsuba::NttThreshold = savedN;
}

// the low half of a product (MulLoAdx.asm and Mulders' recursion), against GMP mod β^n
void MultiplyLowCheck()
{
    int saved = fullnumerics::Karatsuba::MulLoThreshold;
    for (int round = 0; round < 1500; round++)
    {
        size_t la = 1 + rng() % 599, lb = 1 + rng() % 599;
        size_t n = rng() % 3 == 0 ? la + rng() % 3 : 1 + rng() % (la + lb);
        std::vector<uint64_t> a(la), b(lb), r(n, 0xDEADBEEFDEADBEEFull);
        for (auto& x : a) x = rng();
        for (auto& x : b) x = rng();
        if (round % 5 == 0) std::fill(a.begin(), a.end(), ~0ull);
        if (round % 7 == 0) std::fill(b.begin(), b.end(), ~0ull);
        if (round % 3 == 1) { b = a; lb = la; }   // a square: the same span twice
        fullnumerics::Karatsuba::MulLoThreshold = round % 2 == 0 ? saved : 4 + (int)(rng() % 60);
        fullnumerics::Karatsuba::MultiplyLow(a, round % 3 == 1 ? fullnumerics::CSpan(a) : fullnumerics::CSpan(b), r);
        Mpz ma, mb, e, got;
        mpz_import(ma.v, la, 1, 8, 0, 0, a.data());
        mpz_import(mb.v, lb, 1, 8, 0, 0, b.data());
        mpz_mul(e.v, ma.v, mb.v);
        mpz_tdiv_r_2exp(e.v, e.v, 64 * n);
        mpz_import(got.v, n, 1, 8, 0, 0, r.data());
        CHECK(mpz_cmp(e.v, got.v) == 0, "MultiplyLow " + std::to_string(la) + "x" + std::to_string(lb) + " n " + std::to_string(n));
    }
    fullnumerics::Karatsuba::MulLoThreshold = saved;
}

// the high half of a product (Mulders' recursion mirrored): below ⌊a·b / β^n⌋ by at most
// MulHiError(n), against GMP; thresholds and the cross terms' share varied
void MultiplyHighCheck()
{
    int savedT = fullnumerics::Karatsuba::MulHiThreshold, savedP = fullnumerics::Karatsuba::MulHiPercent;
    int savedF = fullnumerics::Karatsuba::MulHiFullFrom;   // varied: the full product on a cheap NTT inside the recursion
    for (int round = 0; round < 1500; round++)
    {
        size_t n = 1 + rng() % 599;
        std::vector<uint64_t> a(n), b(n), r(n, 0xDEADBEEFDEADBEEFull);
        for (auto& x : a) x = rng();
        for (auto& x : b) x = rng();
        if (round % 5 == 0) std::fill(a.begin(), a.end(), ~0ull);
        if (round % 7 == 0) std::fill(b.begin(), b.end(), ~0ull);
        if (round % 11 == 0) std::fill(a.begin() + n / 2, a.end(), 0);
        fullnumerics::Karatsuba::MulHiThreshold = round % 2 == 0 ? savedT : 8 + (int)(rng() % 60);
        fullnumerics::Karatsuba::MulHiPercent = round % 3 == 0 ? savedP : 5 + (int)(rng() % 50);
        fullnumerics::Karatsuba::MulHiFullFrom = round % 4 == 0 ? savedF : 8 + (int)(rng() % 200);
        fullnumerics::Karatsuba::MultiplyHigh(a, b, r);
        Mpz ma, mb, e, got;
        mpz_import(ma.v, n, 1, 8, 0, 0, a.data());
        mpz_import(mb.v, n, 1, 8, 0, 0, b.data());
        mpz_mul(e.v, ma.v, mb.v);
        mpz_tdiv_q_2exp(e.v, e.v, 64 * n);
        mpz_import(got.v, n, 1, 8, 0, 0, r.data());
        mpz_sub(e.v, e.v, got.v);   // the error: 0 <= e <= MulHiError(n)
        CHECK(mpz_sgn(e.v) >= 0 && mpz_cmp_ui(e.v, (unsigned long)fullnumerics::Karatsuba::MulHiError(n)) <= 0,
              "MultiplyHigh " + std::to_string(n));
    }
    fullnumerics::Karatsuba::MulHiThreshold = savedT;
    fullnumerics::Karatsuba::MulHiPercent = savedP;
    fullnumerics::Karatsuba::MulHiFullFrom = savedF;
}

// products modulo β^m - 1: the cyclic FFT forced from small sizes and the folded full product;
// all-ones operands (the β^m - 1 = 0 representation)
void MultiplyModCheck()
{
    for (int round = 0; round < 300; round++)
    {
        size_t minWords = 8 + rng() % 392;
        size_t cyclicFrom = rng() % 3 == 0 ? (size_t)1 << 30 : 8;
        size_t m = fullnumerics::Karatsuba::MulModLength(minWords, cyclicFrom);
        CHECK(m >= minWords, "MulModLength");
        std::vector<uint64_t> a(1 + rng() % m), b(1 + rng() % m), r(m, 0xDEADBEEFDEADBEEFull);
        for (auto& x : a) x = rng();
        for (auto& x : b) x = rng();
        if (rng() % 5 == 0) std::fill(a.begin(), a.end(), ~0ull);
        if (rng() % 5 == 0) std::fill(b.begin(), b.end(), ~0ull);
        if (rng() % 4 == 0) b = a;   // a square (the same words: one transform)
        fullnumerics::Karatsuba::MultiplyMod(a, b == a ? fullnumerics::CSpan(a) : fullnumerics::CSpan(b), r, cyclicFrom);
        Mpz ma, mb, mod, e, got;
        mpz_import(ma.v, a.size(), 1, 8, 0, 0, a.data());
        mpz_import(mb.v, b.size(), 1, 8, 0, 0, b.data());
        mpz_set_ui(mod.v, 1);
        mpz_mul_2exp(mod.v, mod.v, 64 * m);
        mpz_sub_ui(mod.v, mod.v, 1);
        mpz_mul(e.v, ma.v, mb.v);
        mpz_mod(e.v, e.v, mod.v);
        mpz_import(got.v, r.size(), 1, 8, 0, 0, r.data());
        CHECK(mpz_cmp(e.v, got.v) == 0, "MultiplyMod " + std::to_string(a.size()) + "x" + std::to_string(b.size()) + " m " + std::to_string(m));
    }
}

// the quotient alone: small thresholds (the approximation recurses on small numbers), long
// divisors with short quotients (cut down), exact multiples A = B·Q (+ 0/1) put the guard word
// at the boundary (the fallback to the full division)
void QuotientOnly()
{
    auto shaped = [](size_t len) {
        std::vector<uint64_t> w(len);
        for (auto& x : w) x = rng();
        int shape = (int)(rng() % 5);
        if (shape == 0) std::fill(w.begin(), w.end(), ~0ull);
        if (shape == 1) w[0] = 1 + rng() % 15;
        if (w[0] == 0) w[0] = 1;
        return w;
    };
    const int thresholds[] = { 2, 3, 4, 5, 8, 16, 33, 96 };
    for (int round = 0; round < 3000; round++)
    {
        int threshold = thresholds[rng() % 8];
        size_t lb = 1 + rng() % 150, la = lb + (rng() % 3 == 0 ? rng() % 8 : rng() % 250);
        auto b = shaped(lb);
        std::vector<uint64_t> a;
        int kind = (int)(rng() % 6);
        Mpz ma, mb, mq, got;
        mpz_import(mb.v, b.size(), 1, 8, 0, 0, b.data());
        if (kind == 0)
        {
            auto qv = shaped(std::max<size_t>(1, la - lb));
            mpz_import(mq.v, qv.size(), 1, 8, 0, 0, qv.data());
            mpz_mul(ma.v, mb.v, mq.v);
            if (rng() % 2) mpz_add_ui(ma.v, ma.v, 1);
            size_t words = (mpz_sizeinbase(ma.v, 2) + 63) / 64;
            a.assign(words, 0);
            mpz_export(a.data() + (words - (mpz_sizeinbase(ma.v, 2) + 63) / 64), nullptr, 1, 8, 0, 0, ma.v);
        }
        else
        {
            a = shaped(la);
            if (kind == 1) std::copy(b.begin(), b.end(), a.begin());
            mpz_import(ma.v, a.size(), 1, 8, 0, 0, a.data());
        }
        if (a.size() < b.size()) continue;
        std::vector<uint64_t> q(a.size() - b.size() + 1, 0xDEADBEEFDEADBEEFull);
        int savedSplit = fullnumerics::BurnikelZiegler::QuotientSplitFrom;
        if (round % 2) fullnumerics::BurnikelZiegler::QuotientSplitFrom = 2 + (int)(rng() % 40);   // splits on small numbers
        fullnumerics::BurnikelZiegler::Quotient(a, b, q, threshold);
        fullnumerics::BurnikelZiegler::QuotientSplitFrom = savedSplit;
        mpz_tdiv_q(mq.v, ma.v, mb.v);
        mpz_import(got.v, q.size(), 1, 8, 0, 0, q.data());
        CHECK(mpz_cmp(mq.v, got.v) == 0, "quotient alone threshold " + std::to_string(threshold) + " kind " + std::to_string(kind) +
                                             " " + std::to_string(a.size()) + "/" + std::to_string(lb));
    }
}

// division through the Newton reciprocal: small reciprocal bases and block splits make every
// path run on small numbers; a few at the sizes the engine sends there; the reciprocal itself
void NewtonDivide()
{
    auto check = [](const std::vector<uint64_t>& a, const std::vector<uint64_t>& b, int split, int base, size_t cyclicFrom = 0) {
        std::vector<uint64_t> q(a.size() - b.size() + 1, 0xDEADBEEFDEADBEEFull), r(b.size() + 2, 0xDEADBEEFDEADBEEFull);
        fullnumerics::NewtonDivision::DivRem(a, b, q, r, split, base, cyclicFrom);
        Mpz ma, mb, eq, er, gq, gr;
        mpz_import(ma.v, a.size(), 1, 8, 0, 0, a.data());
        mpz_import(mb.v, b.size(), 1, 8, 0, 0, b.data());
        mpz_tdiv_qr(eq.v, er.v, ma.v, mb.v);
        mpz_import(gq.v, q.size(), 1, 8, 0, 0, q.data());
        mpz_import(gr.v, r.size(), 1, 8, 0, 0, r.data());
        CHECK(mpz_cmp(eq.v, gq.v) == 0 && mpz_cmp(er.v, gr.v) == 0,
              "Newton division split " + std::to_string(split) + " base " + std::to_string(base) + " cyclic " + std::to_string(cyclicFrom) + " " +
                  std::to_string(a.size()) + "/" + std::to_string(b.size()));
    };
    auto shaped = [](size_t len) {
        std::vector<uint64_t> w(len);
        for (auto& x : w) x = rng();
        int shape = (int)(rng() % 6);
        if (shape == 0) std::fill(w.begin(), w.end(), ~0ull);
        if (shape == 1) w[0] = 1 + rng() % 15;
        if (shape == 2) { std::fill(w.begin(), w.end(), 0); w[0] = 1ull << (rng() % 64); }
        if (w[0] == 0) w[0] = 1;
        return w;
    };
    const int bases[] = { 2, 3, 4, 5, 8, 16, 64 };
    int savedHi = fullnumerics::Karatsuba::MulHiThreshold;
    bool savedHalves = fullnumerics::NewtonDivision::HighHalves;
    fullnumerics::NewtonDivision::HighHalves = true;   // every platform: the paths with the high halves
    int savedWrapLow = fullnumerics::NewtonDivision::WrapLowPercent;   // varied: a cyclic length below n, its low words apart
    const int wrapLows[] = { 0, 30, 60, 100 };
    for (int round = 0; round < 1500; round++)
    {
        fullnumerics::Karatsuba::MulHiThreshold = round % 2 == 0 ? savedHi : 8 + (int)(rng() % 40); fullnumerics::NewtonDivision::WrapLowPercent = wrapLows[rng() % 4];   // the high halves of q̂ and Ih·e
        int base = bases[rng() % 7], split = (int)(rng() % 4);
        size_t lb = 1 + rng() % 120, la = lb + rng() % 300;
        auto a = shaped(la), b = shaped(lb);
        if (rng() % 4 == 0) std::copy(b.begin(), b.end(), a.begin());
        check(a, b, split, base, rng() % 2 ? 0 : 8 + rng() % 56);   // the products modulo β^m - 1 on small numbers
    }
    check(shaped(20000), shaped(9000), 0, fullnumerics::NewtonDivision::InverseBase);
    check(shaped(30000), shaped(8200), 0, fullnumerics::NewtonDivision::InverseBase);

    // the quotient alone (a guard word, the last block's remainder skipped): random operands,
    // exact multiples A = B·Q (guard word 0: the fallback) and B·Q - 1 (the top boundary)
    {
        int savedSplit = fullnumerics::NewtonDivision::Split, savedBase = fullnumerics::NewtonDivision::InverseBase;
        int savedCyclic = fullnumerics::NewtonDivision::CyclicFrom;
        for (int round = 0; round < 1500; round++)
        {
            fullnumerics::NewtonDivision::Split = (int)(rng() % 4);
            fullnumerics::NewtonDivision::InverseBase = bases[rng() % 7];
            fullnumerics::NewtonDivision::CyclicFrom = rng() % 2 ? 1 << 30 : 8 + (int)(rng() % 56);
            fullnumerics::Karatsuba::MulHiThreshold = round % 2 == 0 ? savedHi : 8 + (int)(rng() % 40); fullnumerics::NewtonDivision::WrapLowPercent = wrapLows[rng() % 4];
            size_t lb = 1 + rng() % 120, la = lb + rng() % 300;
            auto a = shaped(la), b = shaped(lb);
            int kind = (int)(rng() % 4);
            Mpz ma, mb, eq, gq;
            mpz_import(mb.v, b.size(), 1, 8, 0, 0, b.data());
            if (kind >= 2)
            {
                auto qv = shaped(1 + rng() % 200);
                Mpz mq;
                mpz_import(mq.v, qv.size(), 1, 8, 0, 0, qv.data());
                mpz_mul(ma.v, mq.v, mb.v);
                if (kind == 3 && mpz_sgn(ma.v) > 0) mpz_sub_ui(ma.v, ma.v, 1);
                size_t words = (mpz_sizeinbase(ma.v, 2) + 63) / 64;
                a.assign(std::max(words, b.size()), 0);
                size_t count = 0;
                mpz_export(a.data() + (a.size() - words), &count, 1, 8, 0, 0, ma.v);
            }
            else
            {
                mpz_import(ma.v, a.size(), 1, 8, 0, 0, a.data());
            }
            if (a.size() < b.size()) continue;
            std::vector<uint64_t> q(a.size() - b.size() + 1, 0xDEADBEEFDEADBEEFull);
            fullnumerics::NewtonDivision::Quotient(a, b, q);
            mpz_tdiv_q(eq.v, ma.v, mb.v);
            mpz_import(gq.v, q.size(), 1, 8, 0, 0, q.data());
            CHECK(mpz_cmp(eq.v, gq.v) == 0, "Newton quotient kind " + std::to_string(kind) + " " + std::to_string(a.size()) + "/" + std::to_string(b.size()));
        }
        fullnumerics::NewtonDivision::Split = savedSplit;
        fullnumerics::NewtonDivision::InverseBase = savedBase;
        fullnumerics::NewtonDivision::CyclicFrom = savedCyclic;
    }

    for (int round = 0; round < 300; round++)
    {
        size_t s = 1 + rng() % 200;
        auto d = shaped(s);
        d[0] |= 1ull << 63;
        fullnumerics::Karatsuba::MulHiThreshold = round % 2 == 0 ? savedHi : 8 + (int)(rng() % 40); fullnumerics::NewtonDivision::WrapLowPercent = wrapLows[rng() % 4];
        auto inv = fullnumerics::NewtonDivision::Inverse(d, bases[rng() % 7], rng() % 2 ? (size_t)1 << 30 : 8 + rng() % 56);
        Mpz md, exact, got;
        mpz_import(md.v, d.size(), 1, 8, 0, 0, d.data());
        mpz_set_ui(exact.v, 1);
        mpz_mul_2exp(exact.v, exact.v, 128 * s);
        mpz_tdiv_q(exact.v, exact.v, md.v);
        mpz_import(got.v, inv.size(), 1, 8, 0, 0, inv.data());
        mpz_sub(got.v, got.v, exact.v);
        mpz_abs(got.v, got.v);
        CHECK(mpz_cmp_ui(got.v, 4) <= 0, "Newton inverse s " + std::to_string(s));
    }
    fullnumerics::Karatsuba::MulHiThreshold = savedHi;
    fullnumerics::NewtonDivision::HighHalves = savedHalves;
    fullnumerics::NewtonDivision::WrapLowPercent = savedWrapLow;
}

// And into a reused result when the top words cancel (a's and b's disjoint there): the result's
// leading zero words, down to zero itself - against GMP
void AndLeadingZeros()
{
    FullInt shared;
    for (int la = 1; la <= 20; la++)
        for (int lb = 1; lb <= 20; lb++)
            for (int k = 0; k <= std::min(la, lb); k++)
            {
                std::vector<uint64_t> wa(la), wb(lb);
                for (auto& x : wa) x = rng() | 1ull << 63;
                for (auto& x : wb) x = rng() | 1ull << 63;
                for (int i = 0; i < k; i++)   // b's low-aligned word i of the shorter's top k: a's complement
                {
                    int ia = la - std::min(la, lb) + i, ib = lb - std::min(la, lb) + i;
                    wb[ib] = ~wa[ia];
                    if (ib == 0) wb[0] |= 1;   // keep b's top word nonzero
                }
                FullInt a(false, fullnumerics::CSpan(wa)), b(false, fullnumerics::CSpan(wb));
                Mpz ma, mb, e;
                ToMpz(a, ma.v);
                ToMpz(b, mb.v);
                mpz_and(e.v, ma.v, mb.v);
                fullnumerics::And(shared, a, b);
                CHECK(Same(shared, e.v), "And leading zeros " + std::to_string(la) + "/" + std::to_string(lb) + "/" + std::to_string(k));
            }
}

// ToString against GMP on every length 1-140 words (the short path, the fraction leaves, the
// division by halves above) and the digit-boundary shapes: 10^k - 1 (runs of nines), 10^k, all
// ones, powers of two, random; both signs
void ToStringShapes()
{
    char* buf = nullptr;
    for (int n = 1; n <= 140; n++)
        for (int shape = 0; shape < 6; shape++)
        {
            Mpz e;
            if (shape <= 1)   // 10^k - 1 / 10^k with about n words
            {
                unsigned long k = (unsigned long)(n * 19.266) - (n > 1 ? (unsigned long)(rng() % 19) : 0);
                if (k == 0) k = 1;
                mpz_ui_pow_ui(e.v, 10, k);
                if (shape == 0) mpz_sub_ui(e.v, e.v, 1);
            }
            else
            {
                std::vector<uint64_t> w(n);
                for (auto& x : w) x = shape == 2 ? ~0ull : shape == 3 ? 0 : rng();
                if (shape == 3) w[0] = 1ull << (rng() % 64);
                if (w[0] == 0) w[0] = 1;
                mpz_import(e.v, n, 1, 8, 0, 0, w.data());
            }
            if (rng() & 1) mpz_neg(e.v, e.v);
            size_t cnt = 0;
            std::vector<uint64_t> words((mpz_sizeinbase(e.v, 2) + 63) / 64 + 1);
            mpz_export(words.data(), &cnt, 1, 8, 0, 0, e.v);
            FullInt a(mpz_sgn(e.v) < 0, fullnumerics::CSpan(words.data(), cnt));
            buf = mpz_get_str(nullptr, 10, e.v);
            CHECK(a.ToString() == buf, "ToString " + std::to_string(n) + " words shape " + std::to_string(shape));
            void (*freefunc)(void*, size_t);
            mp_get_memory_functions(nullptr, nullptr, &freefunc);
            freefunc(buf, std::strlen(buf) + 1);
        }
}

// Parse against GMP on every decimal length 1-400 (every place in the 19-digit chunks and the
// 8-character groups), random digits / all nines / 1 and zeros, both signs; and a non-digit at
// every place of the shorter texts is refused (the bytes around '0'-'9' and the high ones)
void ParseShapes()
{
    for (int len = 1; len <= 400; len++)
        for (int shape = 0; shape < 3; shape++)
        {
            std::string t(len, '0');
            for (int i = 0; i < len; i++)
                t[i] = shape == 1 ? '9' : shape == 2 ? (i == 0 ? '1' : '0') : (char)('0' + rng() % 10);
            if (t[0] == '0' && len > 1) t[0] = '7';   // no octal prefix
            bool neg = rng() & 1;
            std::string s = (neg ? "-" : "") + t;
            Mpz e;
            mpz_set_str(e.v, s.c_str(), 10);
            CHECK(Same(FullInt::Parse(s), e.v), "Parse " + std::to_string(len) + " shape " + std::to_string(shape));
        }
    const unsigned char badBytes[] = { '/', ':', 0x00, 0x20, 0x7F, 0xFA, 0xFF, 'a' };
    for (int len = 2; len <= 40; len++)
        for (int pos = 1; pos < len; pos++)
            for (unsigned char b : badBytes)
            {
                std::string t(len, '5');
                t[pos] = (char)b;
                bool threw = false;
                try { (void)FullInt::Parse(t); } catch (const std::invalid_argument&) { threw = true; }
                bool trailingSpace = b == 0x20 && pos == len - 1;   // white space around is trimmed
                CHECK(threw != trailingSpace, "Parse refuses a non-digit at " + std::to_string(pos) + " of " + std::to_string(len));
            }
}

// ShiftLeft into a reused result: every shift 1-140 (bits below and from 32, whole words), lengths
// 1-12, small top words (the result's top word zero) and full ones, both signs - against GMP
void ShiftLeftIntoAll()
{
    FullInt shared;
    for (int la = 1; la <= 12; la++)
        for (int shift = 1; shift <= 140; shift++)
        {
            std::vector<uint64_t> w(la);
            for (auto& x : w) x = rng();
            w[0] = shift % 3 == 0 ? 1 + (rng() & 0xFF) : w[0] | 1ull << 63;
            FullInt a(shift % 2 == 0, fullnumerics::CSpan(w));
            Mpz ma, e;
            ToMpz(a, ma.v);
            mpz_mul_2exp(e.v, ma.v, shift);
            fullnumerics::ShiftLeft(shared, a, shift);
            CHECK(Same(shared, e.v), "ShiftLeft into " + std::to_string(la) + " by " + std::to_string(shift));
        }
}

// ShiftLeft / ShiftRight into a result at every length 1-75 and some longer (the object kernels'
// eight- and four-word passes, the last four over the pass before, the short tails), shifts
// across the word boundary, small top words (a leading zero word in the result) and full ones,
// both signs; into a reused result, a fresh one (no room) and one that held a longer number -
// against GMP (>> rounds toward negative infinity)
void ShiftIntoLengths()
{
    static const int shifts[] = { 1, 7, 13, 31, 32, 33, 62, 63, 64, 65, 100, 128, 141 };
    static const int longer[] = { 96, 127, 128, 129, 255, 257, 300 };
    FullInt shared, held;
    for (int k = 0; k < 75 + (int)std::size(longer); k++)
    {
        int la = k < 75 ? k + 1 : longer[k - 75];
        for (int shift : shifts)
            for (int shape = 0; shape < 4; shape++)
            {
                std::vector<uint64_t> w(la);
                for (auto& x : w) x = rng();
                w[0] = shape & 1 ? 1 + (rng() & 0xFF) : w[0] | 1ull << 63;
                FullInt a((shape & 2) != 0, fullnumerics::CSpan(w));
                Mpz ma, e;
                ToMpz(a, ma.v);
                std::string ctx = std::to_string(la) + " by " + std::to_string(shift) + " shape " + std::to_string(shape);
                mpz_mul_2exp(e.v, ma.v, shift);
                fullnumerics::ShiftLeft(shared, a, shift);
                CHECK(Same(shared, e.v), "ShiftLeft into " + ctx);
                FullInt fresh1;
                fullnumerics::ShiftLeft(fresh1, a, shift);
                CHECK(Same(fresh1, e.v), "ShiftLeft into fresh " + ctx);
                held = a * a;
                fullnumerics::ShiftLeft(held, a, shift);
                CHECK(Same(held, e.v), "ShiftLeft into held " + ctx);
                mpz_fdiv_q_2exp(e.v, ma.v, shift);
                fullnumerics::ShiftRight(shared, a, shift);
                CHECK(Same(shared, e.v), "ShiftRight into " + ctx);
                FullInt fresh2;
                fullnumerics::ShiftRight(fresh2, a, shift);
                CHECK(Same(fresh2, e.v), "ShiftRight into fresh " + ctx);
                held = a * a;
                fullnumerics::ShiftRight(held, a, shift);
                CHECK(Same(held, e.v), "ShiftRight into held " + ctx);
            }
    }
    FullInt zero, r(5);   // zero stays one zero word
    fullnumerics::ShiftRight(r, zero, 3);
    CHECK(r == FullInt(0), "ShiftRight of zero");
    fullnumerics::ShiftLeft(r, zero, 3);
    CHECK(r == FullInt(0), "ShiftLeft of zero");
    fullnumerics::ShiftRight(r, FullInt(5), 3);
    CHECK(r == FullInt(0), "ShiftRight to zero");
}

// Add / Subtract into a reused result against GMP on the hard shapes: equal magnitudes, equal top
// words, a = b + 1 at some word (a long borrow, the top words cancelling), carry runs (all ones),
// zero operands; every sign pair, lengths 1-12 and some longer
void AddSubIntoShapes()
{
    FullInt shared;
    for (int round = 0; round < 20000; round++)
    {
        int la = 1 + (int)(rng() % (round % 10 == 0 ? 40 : 12)), lb = 1 + (int)(rng() % (round % 10 == 0 ? 40 : 12));
        int shape = (int)(rng() % 6);
        if (shape <= 2) lb = la;
        std::vector<uint64_t> wa(la), wb(lb);
        for (auto& x : wa) x = rng();
        for (auto& x : wb) x = rng();
        if (shape == 0) wb = wa;                                                   // equal magnitudes
        else if (shape == 1) { int k = (int)(rng() % la); for (int i = 0; i < k; i++) wb[i] = wa[i]; }   // equal top words
        else if (shape == 2)                                                       // a = b + 1 at word k
        {
            int k = (int)(rng() % la);
            for (int i = 0; i < k; i++) wa[i] = wb[i];
            if (wb[k] == ~0ull) wb[k]--;
            wa[k] = wb[k] + 1;
            for (int i = k + 1; i < la; i++) { wa[i] = 0; wb[i] = ~0ull; }
        }
        else if (shape == 3) { for (auto& x : wa) x = ~0ull; }                     // carry runs
        else if (shape == 4) { for (auto& x : wa) x = 0; la = 1; wa.resize(1); }   // zero
        if (wa[0] == 0 && la > 1) wa[0] = 1;
        if (wb[0] == 0 && lb > 1) wb[0] = 1;
        FullInt a(rng() & 1, fullnumerics::CSpan(wa)), b(rng() & 1, fullnumerics::CSpan(wb));
        Mpz ma, mb, e;
        ToMpz(a, ma.v);
        ToMpz(b, mb.v);
        std::string ctx = std::to_string(la) + "/" + std::to_string(lb) + " shape " + std::to_string(shape);
        mpz_add(e.v, ma.v, mb.v);
        fullnumerics::Add(shared, a, b);
        CHECK(Same(shared, e.v), "Add into " + ctx);
        mpz_sub(e.v, ma.v, mb.v);
        fullnumerics::Subtract(shared, a, b);
        CHECK(Same(shared, e.v), "Subtract into " + ctx);
        FullInt fresh;   // a fresh (inline) result
        fullnumerics::Subtract(fresh, b, a);
        mpz_sub(e.v, mb.v, ma.v);
        CHECK(Same(fresh, e.v), "Subtract into fresh " + ctx);
    }
}

// the in-place API (Add(result, a, b) etc.) and the compound operators against the plain
// operators: result fresh, reused across sizes, and the same object as a or b
void InPlaceApi()
{
    FullInt shared;
    for (int round = 0; round < 3000; round++)
    {
        int la = 1 + (int)(rng() % (round % 3 == 0 ? 90 : 9)), lb = 1 + (int)(rng() % (round % 3 == 0 ? 90 : 9));
        FullInt a = RandomValue(la), b = RandomValue(lb);
        int shift = (int)(rng() % 200);
        std::string ctx = std::to_string(la) + "/" + std::to_string(lb) + " round " + std::to_string(round);

        fullnumerics::Add(shared, a, b);
        CHECK(shared == a + b, "Add " + ctx);
        fullnumerics::Subtract(shared, a, b);
        CHECK(shared == a - b, "Subtract " + ctx);
        fullnumerics::Multiply(shared, a, b);
        CHECK(shared == a * b, "Multiply " + ctx);
        fullnumerics::ShiftLeft(shared, a, shift);
        CHECK(shared == (a << shift), "ShiftLeft " + ctx);
        fullnumerics::ShiftRight(shared, a, shift);
        CHECK(shared == (a >> shift), "ShiftRight " + ctx);
        fullnumerics::And(shared, a, b);
        CHECK(shared == (a & b), "And " + ctx);
        fullnumerics::Or(shared, a, b);
        CHECK(shared == (a | b), "Or " + ctx);
        fullnumerics::Xor(shared, a, b);
        CHECK(shared == (a ^ b), "Xor " + ctx);
        if (!b.IsZero())
        {
            fullnumerics::Divide(shared, a, b);
            CHECK(shared == a / b, "Divide " + ctx);
            fullnumerics::Remainder(shared, a, b);
            CHECK(shared == a % b, "Remainder " + ctx);
            FullInt d(a), m(a), e(b);
            fullnumerics::Divide(d, d, b);
            CHECK(d == a / b, "Divide into a " + ctx);
            fullnumerics::Remainder(m, m, b);
            CHECK(m == a % b, "Remainder into a " + ctx);
            fullnumerics::Divide(e, a, e);
            CHECK(e == a / b, "Divide into b " + ctx);
        }
        FullInt g(a), h(b);
        g &= b;
        CHECK(g == (a & b), "&= " + ctx);
        h ^= a;
        CHECK(h == (a ^ b), "^= " + ctx);

        FullInt x(a);   // into a
        fullnumerics::Add(x, x, b);
        CHECK(x == a + b, "Add into a " + ctx);
        fullnumerics::Subtract(x, x, b);
        CHECK(x == a, "Subtract into a " + ctx);
        fullnumerics::Multiply(x, x, b);
        CHECK(x == a * b, "Multiply into a " + ctx);
        FullInt y(b);   // into b
        fullnumerics::Add(y, a, y);
        CHECK(y == a + b, "Add into b " + ctx);
        fullnumerics::Subtract(y, a, y);
        CHECK(y == -b, "Subtract into b " + ctx);
        FullInt z(a);   // both operands are the result
        fullnumerics::Add(z, z, z);
        CHECK(z == a + a, "Add z = z + z " + ctx);

        FullInt c(a);   // compound operators, a few steps in a row (the carry room is reused)
        c += b; c += b; c -= a; c *= b; c -= b;
        CHECK(c == (a + b + b - a) * b - b, "compound " + ctx);
    }

    FullInt acc = FullInt(UINT64_MAX) * FullInt(UINT64_MAX);   // a long run of += 1
    FullInt expect = acc;
    for (int i = 0; i < 1000; i++) ++acc;
    CHECK(acc == expect + FullInt(1000), "++ x1000");
}

// decimal text by halves against GMP: powers of ten and neighbours, zero runs, random
// digits; default and tiny thresholds (deep recursion)
void DecimalByHalves()
{
    std::vector<std::string> texts;
    for (int e : { 19, 38, 76, 152, 304, 608, 1216, 2432, 4864, 9728, 20000, 40000, 80000 })   // (the prepared powers' NTT transforms from ~20000)
    {
        std::string p = "1" + std::string(e, '0');
        texts.push_back(p);                          // 10^e
        texts.push_back(std::string(e, '9'));        // 10^e - 1
        texts.push_back("1" + std::string(e - 1, '0') + "1");   // 10^e + 1
    }
    for (int i = 0; i < 33; i++)
    {
        size_t digits = 20 + rng() % (i < 25 ? 3000 : i < 30 ? 30000 : 120000);
        std::string t(1, (char)('1' + rng() % 9));
        while (t.size() < digits)
            t += (rng() % 10 == 0) ? std::string(1 + rng() % 120, '0') : std::string(1, (char)('0' + rng() % 10));
        texts.push_back(t);
    }

    int savedTo = fullnumerics::DecimalConversion::ToStringThreshold, savedParse = fullnumerics::DecimalConversion::ParseThreshold;
    int savedPrepared = fullnumerics::DecimalConversion::PreparedFrom;
    for (auto [to, parse] : { std::pair{ savedTo, savedParse }, std::pair{ 2, 20 }, std::pair{ 3, 39 }, std::pair{ 5, 100 } })
    {
        fullnumerics::DecimalConversion::ToStringThreshold = to;
        fullnumerics::DecimalConversion::ParseThreshold = parse;
        // small thresholds: the division by prepared powers from small powers too
        fullnumerics::DecimalConversion::PreparedFrom = to == savedTo ? savedPrepared : 2 + to;
        for (auto& t : texts)
        {
            if (to != savedTo && t.size() > 5000) continue;
            for (const std::string& text : { t, "-" + t })
            {
                FullInt x = FullInt::Parse(text);
                Mpz e, got;
                mpz_set_str(e.v, text.c_str(), 10);
                ToMpz(x, got.v);
                CHECK(mpz_cmp(e.v, got.v) == 0, "Parse by halves " + std::to_string(text.size()) + " chars, thresholds " + std::to_string(to));
                CHECK(x.ToString() == text, "ToString by halves " + std::to_string(text.size()) + " chars, thresholds " + std::to_string(to));
            }
        }
    }
    fullnumerics::DecimalConversion::ToStringThreshold = savedTo;
    fullnumerics::DecimalConversion::ParseThreshold = savedParse;
    fullnumerics::DecimalConversion::PreparedFrom = savedPrepared;
}

}  // namespace

// Fullint64SubCmpNWIN against a plain compare + subtract: random words and the hard shapes (equal,
// differing only low, top words differing by one with long zero runs in the difference)
static void SubCmpNKernel()
{
    for (int round = 0; round < 20000; round++)
    {
        size_t n = 1 + rng() % (round % 20 == 0 ? 300 : 40);
        std::vector<uint64_t> a(n), b(n);
        for (auto& x : a) x = rng();
        int shape = (int)(rng() % 6);
        if (shape == 0) b = a;                                       // equal
        else if (shape == 1) { b = a; b[n - 1 - rng() % n] ^= 1ull << (rng() % 64); }   // one bit
        else if (shape == 2)                                         // a = b + 1 at some word: borrow run
        {
            for (auto& x : b) x = rng();
            size_t k = rng() % n;
            for (size_t i = 0; i < k; i++) a[i] = b[i];
            if (k < n)
            {
                b[k] = rng() >> 1; a[k] = b[k] + (rng() & 1);   // +1: the difference 1 at the bottom
                for (size_t i = k + 1; i < n; i++) { a[i] = 0; b[i] = ~0ull; }
                if (rng() & 1) std::swap(a, b);
            }
        }
        else if (shape == 3) { for (auto& x : b) x = rng(); }
        else if (shape == 4) { b = a; size_t k = rng() % n; for (size_t i = k; i < n; i++) b[i] = rng(); }
        else { for (auto& x : a) x = 0; for (auto& x : b) x = 0; a[rng() % n] = rng(); b[rng() % n] = rng(); }

        // reference
        size_t i = 0;
        while (i < n && a[i] == b[i]) i++;
        bool swap = i < n && a[i] < b[i];
        std::vector<uint64_t> e(n, 0);
        const auto& x = swap ? b : a; const auto& y = swap ? a : b;
        uint64_t borrow = 0;
        for (size_t j = n; j-- > i;)
        {
            uint64_t d = x[j] - y[j] - borrow;
            borrow = (x[j] < y[j]) || (x[j] == y[j] && borrow) ? 1 : 0;
            e[j] = d;
        }
        size_t off = i;
        while (off < n && e[off] == 0) off++;

        std::vector<uint64_t> r(n + 1, 0x5A5A5A5A5A5A5A5Aull);
        uint64_t got = Fullint64SubCmpNWIN(a.data(), b.data(), r.data(), (int64_t)n);
        bool ok = (uint32_t)got == off && (got >> 32 & 0x7FFFFFFF) == 0 && (off == n || (got >> 63 != 0) == swap);
        for (size_t j = off; ok && j < n; j++) ok = r[j] == e[j];
        ok = ok && r[n] == 0x5A5A5A5A5A5A5A5Aull;
        for (size_t j = 0; ok && j < i && i < n; j++) ok = r[j] == 0x5A5A5A5A5A5A5A5Aull;   // above i untouched
        CHECK(ok, "SubCmpN kernel");

#if FULLINT_WORD64
        // the header form (x64): off / size / neg written by the kernel, both its paths
        for (int neg0 = 0; neg0 < 2; neg0++)
        {
            uint32_t hdr[3] = { 0xDEADu, (uint32_t)n, (uint32_t)neg0 };
            std::vector<uint64_t> r2(n + 1, 0x5A5A5A5A5A5A5A5Aull);
            Fullint64SubCmpNHdrWIN(a.data(), b.data(), r2.data(), hdr);
            bool ok2;
            if (off == n)
                ok2 = r2[0] == 0 && hdr[0] == 0 && hdr[1] == 1 && (hdr[2] & 0xFF) == 0;
            else
            {
                ok2 = hdr[0] == off && hdr[1] == n - off && (hdr[2] & 0xFF) == (uint32_t)(neg0 ^ (swap ? 1 : 0));
                for (size_t j = off; ok2 && j < n; j++) ok2 = r2[j] == e[j];
            }
            ok2 = ok2 && r2[n] == 0x5A5A5A5A5A5A5A5Aull;
            CHECK(ok2, "SubCmpNHdr kernel");
        }
#endif
    }
}

// the compare kernels at equal lengths (the engine decides different lengths and top words
// itself, so random pairs rarely reach them): equal numbers, and one word differing either way at
// every position - the AVX2 kernel's short (1-3), overlapping (4-8) and loop paths
static void CompareKernels()
{
    for (int n = 1; n <= 70; n++)
        for (int pos = -1; pos < n; pos++)
            for (int dir = 0; dir < 2; dir++)
            {
                std::vector<uint64_t> a(n), b;
                for (auto& x : a) x = rng();
                b = a;
                int expect = 0;
                if (pos >= 0)
                {
                    uint64_t lo = rng() >> 1, hi = lo + 1 + (rng() & 0xFF);
                    a[pos] = dir ? hi : lo; b[pos] = dir ? lo : hi;
                    expect = dir ? 1 : -1;
                }
                CHECK(Fullint64CompareWIN(a.data(), b.data(), n, n) == expect, "Compare kernel");
#if FULLINT_X64
                if (fullnumerics::Cpu::Has(fullnumerics::Cpu::Avx2))
                    CHECK(Fullint64CompareWIN_avx2(a.data(), b.data(), n, n) == expect, "CompareAvx2 kernel");
                CHECK(Fullint64CmpNWIN(a.data(), b.data(), n) == expect, "CmpN kernel");
                // the whole compare on the objects (x64: CmpObj): both signs, and mixed signs
                for (int sg = 0; sg < 4; sg++)
                {
                    bool na = sg & 1, nb = (sg >> 1) & 1;
                    if (a[0] == 0 || b[0] == 0) continue;   // normalized numbers only
                    FullInt fa(na, fullnumerics::CSpan(a)), fb(nb, fullnumerics::CSpan(b));
                    int want = na != nb ? (na ? -1 : 1) : (na ? -expect : expect);
                    CHECK(fullnumerics::detail::FullIntEngine::Compare(fa, fb) == want, "Compare objects");
                }
#elif FULLINT_X86
                if (fullnumerics::Cpu::Has(fullnumerics::Cpu::Sse2))
                    CHECK(Fullint64CompareWIN_sse2(a.data(), b.data(), n, n) == expect, "CompareSse2 kernel");
#endif
            }
}

// the public API as C#: bytes (BigInteger semantics) and words in both orders, conversions,
// formats, Parse / TryParse; GMP is the reference
void ApiChecks()
{
    using fullnumerics::WordOrder;
    for (int round = 0; round < 3000; round++)
    {
        int words = 1 + (int)(rng() % (round % 10 == 0 ? 40 : 4));
        FullInt v = round < 3 ? FullInt(round - 1) : RandomValue(words);
        if (round % 7 == 0)   // a byte boundary: the top byte 0x80 or 0x7F..., the rest random
        {
            std::vector<uint8_t> b(1 + rng() % 20);
            for (auto& x : b) x = (uint8_t)rng();
            b.back() = (rng() & 1) ? 0x80 : (uint8_t)(rng() % 256);
            if (rng() & 1) for (size_t k = 0; k + 1 < b.size(); k++) b[k] = 0;
            v = FullInt::FromBytes(b, true);
            if (rng() & 1) v = -v;
        }
        Mpz m, mag, t;
        ToMpz(v, m.v);
        mpz_abs(mag.v, m.v);

        // words: the magnitude, both orders, as mpz_export
        auto lsf = v.ToWords(WordOrder::LeastSignificantFirst);
        auto msf = v.ToWords(WordOrder::MostSignificantFirst);
        std::vector<uint64_t> rev(msf.rbegin(), msf.rend());
        CHECK(lsf == rev && lsf.size() == v.GetWordCount(), "ToWords orders");
        mpz_import(t.v, lsf.size(), -1, sizeof(uint64_t), 0, 0, lsf.data());
        CHECK(mpz_cmp(t.v, mag.v) == 0, "ToWords is the magnitude");
        CHECK(FullInt::FromWords(lsf, WordOrder::LeastSignificantFirst, v.IsNegative()) == v, "FromWords lsf");
        CHECK(FullInt::FromWords(msf, WordOrder::MostSignificantFirst, v.IsNegative()) == v, "FromWords msf");
        std::vector<uint64_t> shortW(lsf.size() - 1);
        size_t n = 99;
        CHECK(!v.TryWriteWords(shortW, n, WordOrder::LeastSignificantFirst) && n == 0, "TryWriteWords short");

        for (bool be : { false, true })
        {
            // signed: x = bytes as unsigned, minus 2^(8n) when negative; the fewest bytes
            auto sb = v.ToBytes(false, be);
            CHECK(sb.size() == v.GetByteCount(), "GetByteCount");
            std::vector<uint8_t> le = sb;
            if (be) std::reverse(le.begin(), le.end());
            mpz_import(t.v, le.size(), -1, 1, 0, 0, le.data());
            if (v.IsNegative())
            {
                Mpz p;
                mpz_ui_pow_ui(p.v, 2, 8 * le.size());
                mpz_sub(t.v, t.v, p.v);
                CHECK((le.back() & 0x80) != 0, "negative: the top bit");
                CHECK(le.size() == 1 || !(le.back() == 0xFF && (le[le.size() - 2] & 0x80)), "negative: the fewest bytes");
            }
            else
            {
                CHECK((le.back() & 0x80) == 0, "positive: no top bit");
                CHECK(le.size() == 1 || !(le.back() == 0 && !(le[le.size() - 2] & 0x80)), "positive: the fewest bytes");
            }
            CHECK(mpz_cmp(t.v, m.v) == 0, "ToBytes signed value");
            CHECK(FullInt::FromBytes(sb, false, be) == v, "FromBytes signed");

            if (!v.IsNegative())
            {
                auto ub = v.ToBytes(true, be);
                std::vector<uint8_t> ule = ub;
                if (be) std::reverse(ule.begin(), ule.end());
                size_t cnt = 0;
                std::vector<uint8_t> e(mpz_sizeinbase(mag.v, 256) + 1);
                mpz_export(e.data(), &cnt, -1, 1, 0, 0, mag.v);
                if (cnt == 0) { cnt = 1; e[0] = 0; }
                e.resize(cnt);
                CHECK(ule == e, "ToBytes unsigned = mpz_export");
                CHECK(FullInt::FromBytes(ub, true, be) == v, "FromBytes unsigned");
            }
            else
            {
                bool threw = false;
                try { (void)v.ToBytes(true, be); } catch (const std::overflow_error&) { threw = true; }
                CHECK(threw, "unsigned bytes of a negative value throw");
            }
            std::vector<uint8_t> shortB(sb.size() - 1);
            CHECK(!v.TryWriteBytes(shortB, n, false, be) && n == 0, "TryWriteBytes short");
        }

        // formats: X / x / B in two's complement (as C# / BigInteger), D with a width, against GMP:
        // the value mod base^count, count the fewest digits that keep the sign
        std::string sign = v.IsNegative() ? "-" : "";
        auto twos = [&](int bits, bool lower, size_t least) {
            Mpz t, one;
            size_t signBits;
            if (v.IsNegative()) { mpz_sub_ui(t.v, mag.v, 1); signBits = (mpz_sgn(t.v) == 0 ? 0 : mpz_sizeinbase(t.v, 2)) + 1; }
            else signBits = (mpz_sgn(mag.v) == 0 ? 0 : mpz_sizeinbase(mag.v, 2)) + 1;
            size_t count = std::max((signBits + bits - 1) / bits, least);
            if (v.IsNegative()) { mpz_set_ui(one.v, 1); mpz_mul_2exp(t.v, one.v, count * bits); mpz_sub(t.v, t.v, mag.v); }
            else mpz_set(t.v, mag.v);
            std::vector<char> b(count * bits + 3);
            mpz_get_str(b.data(), bits == 4 ? (lower ? 16 : -16) : 2, t.v);
            std::string s = b.data();
            if (s == "0") s.clear();
            return std::string(count - s.size(), '0') + s;
        };
        CHECK(v.ToString("X") == twos(4, false, 0) && v.ToString("x") == twos(4, true, 0), "format X (two's complement)");
        CHECK(v.ToString("B") == twos(1, false, 0), "format B (two's complement)");
        CHECK(v.ToString("X40") == twos(4, false, 40), "format X40");
        std::string dec = MpzDec(mag.v);
        std::string padded = dec.size() < 50 ? std::string(50 - dec.size(), '0') + dec : dec;
        CHECK(v.ToString("D50") == sign + padded && v.ToString("D") == v.ToString(), "format D");
        CHECK(v.Sign() == mpz_sgn(m.v) && v.IsEven() == (mpz_even_p(m.v) != 0), "Sign, IsEven");
    }

    CHECK(FullInt(255).ToString("X") == "0FF" && FullInt(-255).ToString("X") == "F01" && FullInt(-1).ToString("X") == "F" &&
          FullInt(-128).ToString("X") == "80" && FullInt(127).ToString("x") == "7f" && FullInt(0).ToString("X") == "0" &&
          FullInt(3).ToString("B") == "011" && FullInt(-1).ToString("B") == "1" && FullInt(-1).ToString("X4") == "FFFF",
          "X / B as BigInteger");

    // conversions to the integer types
    CHECK((int64_t)FullInt(INT64_MIN) == INT64_MIN && (int64_t)FullInt(INT64_MAX) == INT64_MAX, "int64 ends");
    CHECK((uint64_t)FullInt(UINT64_MAX) == UINT64_MAX && (int)FullInt(-5) == -5 && (uint8_t)FullInt(255) == 255, "small types");
    auto overflows = [](auto f) { try { f(); } catch (const std::overflow_error&) { return true; } return false; };
    CHECK(overflows([] { (void)(int64_t)(FullInt(INT64_MAX) + FullInt(1)); }), "int64 overflow");
    CHECK(overflows([] { (void)(int64_t)(FullInt(INT64_MIN) - FullInt(1)); }), "int64 underflow");
    CHECK(overflows([] { (void)(uint64_t)FullInt(-1); }), "uint64 of -1");
    CHECK(overflows([] { (void)(uint8_t)FullInt(256); }), "uint8 overflow");
    CHECK(overflows([] { (void)(int8_t)FullInt(-129); }), "int8 underflow");
    CHECK((int8_t)FullInt(-128) == -128, "int8 min");

    // Parse / TryParse
    CHECK(FullInt::Parse("  +42 ") == FullInt(42) && FullInt::Parse(" -ff ", 16) == FullInt(-255), "Parse forms");
    for (const char* bad : { "", " ", "-", "+", "12a", "1 2", "0x", "0xG", "0x1F", "-0xff", "--1", "+-1", "-+1", "++1", "- 1", "1.5", "1e5", "x1f" })
    {
        FullInt r(7);
        CHECK(!FullInt::TryParse(bad, r) && r.IsZero(), std::string("TryParse rejects '") + bad + "'");
        bool threw = false;
        try { (void)FullInt::Parse(bad); } catch (const std::invalid_argument&) { threw = true; }
        CHECK(threw, std::string("Parse throws for '") + bad + "'");
    }
    bool threw = false;
    try { (void)FullInt(1).ToString("Q"); } catch (const std::invalid_argument&) { threw = true; }
    CHECK(threw, "unknown format throws");

    // double / float: correctly rounded, the reference strtod / strtof of the decimal text
    for (int round = 0; round < 3000; round++)
    {
        FullInt v = RandomValue(1 + (int)(rng() % (round % 10 == 0 ? 20 : 3)));
        if (round % 3 == 0) v = v >> (int)(rng() % 64);
        std::string dec = v.ToString();
        CHECK((double)v == std::strtod(dec.c_str(), nullptr), "double of " + dec);
        CHECK((float)v == std::strtof(dec.c_str(), nullptr), "float of " + dec);
        double d = std::ldexp((double)(rng() >> 11) * ((rng() & 1) ? 1 : -1), (int)(rng() % 1000) - 60);
        Mpz e;
        mpz_set_d(e.v, d);   // truncates toward zero
        CHECK(Same(FullInt::FromDouble(d), e.v), "FromDouble");
        Mpz m;
        ToMpz(v, m.v);
        int64_t bl = v.IsNegative() ? (int64_t)(mpz_add_ui(m.v, m.v, 1), mpz_sgn(m.v) == 0 ? 0 : mpz_sizeinbase(m.v, 2))
                                     : (int64_t)(mpz_sgn(m.v) == 0 ? 0 : mpz_sizeinbase(m.v, 2));
        CHECK(v.GetBitLength() == bl, "GetBitLength of " + dec);
    }
    CHECK((double)FullInt::Parse("9007199254740993") == 9007199254740992.0, "a tie to even");
    CHECK((double)FullInt::Parse("9223372036854775807") == 9223372036854775808.0, "2^63 - 1 rounds up");
    CHECK(std::isinf((double)(FullInt(1) << 5000)) && std::isinf((float)(FullInt(1) << 200)), "infinities");
    CHECK(FullInt::FromDouble(-0.75).IsZero() && FullInt::FromDouble(-1e300) == -FullInt::FromDouble(1e300), "FromDouble: below 1, the sign");
    CHECK(FullInt(-129).GetBitLength() == 8 && FullInt(-128).GetBitLength() == 7 && FullInt(-1).GetBitLength() == 0, "GetBitLength negatives");

    // DivRem, ^ as XOR
    FullInt r;
    FullInt q = DivRem(FullInt(-17), FullInt(5), r);
    CHECK(q == FullInt(-3) && r == FullInt(-2), "DivRem truncates");
    CHECK((FullInt(12) ^ FullInt(10)) == FullInt(6) && (FullInt(-1) ^ FullInt(5)) == FullInt(-6), "^ is XOR");
}

// The kernel versions (kmul, klogic, kdiv, ktodec): every one this CPU runs gives GMP's results;
// one it cannot run is refused by Set, SetText and the profile, and never switched to
// Every function with an output parameter must give the same answer when that output is the same
// object as one of the inputs (all of them read their inputs before writing).
void AliasedOutputs()
{
    using namespace fullnumerics;
    auto values = [](int i) {
        static const int lens[] = {0, 1, 2, 3, 5, 9, 17};
        FullInt v = lens[i % 7] == 0 ? FullInt(i % 3 - 1) : RandomValue(lens[i % 7]);
        return v;
    };
    const RoundingMode modes[] = {RoundingMode::HalfEven, RoundingMode::Up, RoundingMode::Floor};
    for (int i = 0; i < 300; i++)
    {
        FullInt a = values(i), b = values(i / 7 + 3);
        if (i % 11 == 0) b = FullInt(0);
        int k = (int)(rng() % 45);
        RoundingMode mode = modes[i % 3];

        {   // ExtendedGcd: x or y the same as left or right
            FullInt x0, y0, g0 = ExtendedGcd(a, b, x0, y0);
            FullInt t = a, y; FullInt g = ExtendedGcd(t, b, t, y);
            CHECK(g == g0 && t == x0 && y == y0, "ExtendedGcd x = left");
            t = b; FullInt x; g = ExtendedGcd(a, t, x, t);
            CHECK(g == g0 && x == x0 && t == y0, "ExtendedGcd y = right");
            t = a; g = ExtendedGcd(t, b, x, t);
            CHECK(g == g0 && x == x0 && t == y0, "ExtendedGcd y = left");
            t = b; g = ExtendedGcd(a, t, t, y);
            CHECK(g == g0 && t == x0 && y == y0, "ExtendedGcd x = right");
        }
        if (!b.IsZero())
        {
            FullInt r0, q0 = DivRem(a, b, r0);
            FullInt t = a; FullInt q = DivRem(t, b, t);
            CHECK(q == q0 && t == r0, "DivRem remainder = dividend");
            t = b; q = DivRem(a, t, t);
            CHECK(q == q0 && t == r0, "DivRem remainder = divisor");
            FullInt u = a, w = b; DivRem(u, w, u, w);
            CHECK(u == q0 && w == r0, "DivRem(q, r) = (dividend, divisor)");
            u = a; w = b; DivRem(w, u, u, w);
            CHECK(w == q0 && u == r0, "DivRem(q, r) = (divisor, dividend)");
            FullInt d0; Divide(d0, a, b, mode);
            t = a; Divide(t, t, b, mode); CHECK(t == d0, "Divide(mode) result = dividend");
            t = b; Divide(t, a, t, mode); CHECK(t == d0, "Divide(mode) result = divisor");
            FullInt i0;
            bool has = TryModInverse(a, b, i0);
            t = a; CHECK(TryModInverse(t, b, t) == has && (!has || t == i0), "TryModInverse result = value");
            t = b; CHECK(TryModInverse(a, t, t) == has && (!has || t == i0), "TryModInverse result = modulus");
        }
        {
            FullInt m0; MultiplyByPow10(m0, a, k);
            FullInt t = a; MultiplyByPow10(t, t, k); CHECK(t == m0, "MultiplyByPow10 in place");
            FullInt d0; DivideByPow10(d0, a, k, mode);
            t = a; DivideByPow10(t, t, k, mode); CHECK(t == d0, "DivideByPow10 in place");
            FullInt r0, q0 = DivRemByPow10(a, k, r0);
            t = a; FullInt q = DivRemByPow10(t, k, t); CHECK(q == q0 && t == r0, "DivRemByPow10 remainder = value");
            FullInt u = a, w; DivRemByPow10(u, w, u, k); CHECK(u == q0 && w == r0, "DivRemByPow10(q, r) q = value");
            u = a; DivRemByPow10(w, u, u, k); CHECK(w == q0 && u == r0, "DivRemByPow10(q, r) r = value");
            uint64_t m = rng();
            FullInt p0; Multiply(p0, a, m);
            t = a; Multiply(t, t, m); CHECK(t == p0, "Multiply(word) in place");
        }
        if (!a.IsNegative())
        {
            FullInt r0, s0 = IntegerSqrtRem(a, r0);
            FullInt t = a; FullInt s = IntegerSqrtRem(t, t); CHECK(s == s0 && t == r0, "IntegerSqrtRem remainder = value");
        }
        {
            int deg = a.IsNegative() ? 3 + 2 * (i % 2) : 3 + i % 3;
            FullInt r0, s0 = IntegerRootRem(a, deg, r0);
            FullInt t = a; FullInt s = IntegerRootRem(t, deg, t); CHECK(s == s0 && t == r0, "IntegerRootRem remainder = value");
        }
    }
}

// The half gcd as it runs for users (no threshold moved), the Montgomery kernels' lengths
// n = 2 (mod 4) above 2, the Lucas test from 24 words, and the shared / per-thread caches under
// several threads, against GMP and the single-threaded answers.
void ShippedPathsAndThreads()
{
    using namespace fullnumerics;
    auto positive = [](int words) { return Abs(RandomValue(words)) + FullInt(1); };
    for (int words : {400, 700, 1500})
    {
        FullInt a = positive(words), b = positive(words - 5), c = positive(words / 3);
        std::pair<FullInt, FullInt> pairs[] = {{a, b}, {a * c, b * c}, {a, a - positive(3)}};
        for (auto& [x, y] : pairs)
        {
            Mpz mx, my, mg;
            ToMpz(x, mx.v);
            ToMpz(y, my.v);
            mpz_gcd(mg.v, mx.v, my.v);
            CHECK(Same(GreatestCommonDivisor(x, y), mg.v), "gcd at the shipped thresholds");
            FullInt fx, fy, g = ExtendedGcd(x, y, fx, fy);
            CHECK(Same(g, mg.v) && x * fx + y * fy == g, "ExtendedGcd at the shipped thresholds");
        }
        FullInt n = b.IsEven() ? b + 1 : b;
        Mpz ma, mn;
        ToMpz(a, ma.v);
        ToMpz(n, mn.v);
        CHECK(JacobiSymbol(a, n) == mpz_jacobi(ma.v, mn.v), "Jacobi at the shipped thresholds");
    }
    for (int words : {6, 10, 14, 18, 22, 26, 30})
        for (int i = 0; i < 4; i++)
        {
            FullInt m = positive(words) | FullInt(1) | (FullInt(1) << (64 * words - 1));
            FullInt x = positive(words + 1) % m, e = positive(2);
            Mpz mm, mx, me, want;
            ToMpz(m, mm.v);
            ToMpz(x, mx.v);
            ToMpz(e, me.v);
            mpz_powm(want.v, mx.v, me.v, mm.v);
            CHECK(Same(ModPow(x, e, m), want.v), "ModPow at the kernel lengths");
        }
    for (int words : {24, 25, 31})
    {
        FullInt p = NextProbablePrime(positive(words)), q = NextProbablePrime(positive(13));
        Mpz mp;
        ToMpz(p, mp.v);
        CHECK(mpz_probab_prime_p(mp.v, 25) != 0, "NextProbablePrime from 24 words");
        CHECK(!IsProbablePrime(p * q) && IsProbablePrime(p, 8), "IsProbablePrime from 24 words");
    }
    FullInt m2203 = (FullInt(1) << 2203) - 1;
    CHECK(IsProbablePrime(m2203) && !IsProbablePrime(m2203 + 2), "Mersenne 2^2203 - 1");

    std::vector<FullInt> inputs;
    for (int i = 0; i < 24; i++) inputs.push_back(positive(40 + 120 * (i % 6)));
    const int ks[] = {25, 1100, 1300, 2500, 9000};
    auto work = [&](size_t i) {
        const FullInt& x = inputs[i];
        std::string s = x.ToString() + " " + std::to_string(x.GetDecimalDigitCount());
        for (int k : ks)
            s += " " + DivideByPow10(x, k, RoundingMode::HalfEven).ToString().substr(0, 12) + " " +
                 std::to_string(MultiplyByPow10(x, k % 2000).GetBitLength());
        s += " " + GreatestCommonDivisor(x, inputs[(i + 1) % inputs.size()]).ToString();
        if (i % 6 == 0) s += IsProbablePrime(x | FullInt(1)) ? " p" : " c";
        return s;
    };
    std::vector<std::string> expected;
    for (size_t i = 0; i < inputs.size(); i++) expected.push_back(work(i));
    std::vector<std::future<bool>> runs;
    for (int t = 0; t < 8; t++)
        runs.push_back(std::async(std::launch::async, [&, t] {
            bool ok = true;
            for (size_t j = 0; j < inputs.size() * 4; j++)
            {
                size_t i = (j + 3 * t) % inputs.size();
                ok = ok && work(i) == expected[i];
            }
            return ok;
        }));
    for (auto& r : runs) CHECK(r.get(), "the same answers from 8 threads");
}

// TestBit / SetBit / ClearBit / FlipBit in two's complement against GMP's mpz_tstbit / setbit /
// clrbit / combit; PopCount and TrailingZeroCount against mpz_popcount / mpz_scan1
void BitsAgainstGmp()
{
    using namespace fullnumerics;
    std::vector<FullInt> values = {FullInt(0), FullInt(1), FullInt(-1), FullInt(2), FullInt(-2), FullInt(INT64_MIN), FullInt(UINT64_MAX),
                                   -(FullInt(1) << 64), (FullInt(1) << 64) - 1};
    for (int i = 0; i < 80; i++) values.push_back(RandomValue(1 + i % 5));
    for (const FullInt& v : values)
    {
        Mpz mv, e;
        ToMpz(v, mv.v);
        for (int64_t index : {0, 1, 5, 63, 64, 65, 127, 128, 200, 333})
        {
            CHECK(TestBit(v, index) == (mpz_tstbit(mv.v, (mp_bitcnt_t)index) != 0), "TestBit");
            mpz_set(e.v, mv.v); mpz_setbit(e.v, (mp_bitcnt_t)index);
            CHECK(Same(SetBit(v, index), e.v), "SetBit");
            mpz_set(e.v, mv.v); mpz_clrbit(e.v, (mp_bitcnt_t)index);
            CHECK(Same(ClearBit(v, index), e.v), "ClearBit");
            mpz_set(e.v, mv.v); mpz_combit(e.v, (mp_bitcnt_t)index);
            CHECK(Same(FlipBit(v, index), e.v), "FlipBit");
        }
        if (!v.IsNegative()) CHECK(PopCount(v) == (int64_t)mpz_popcount(mv.v), "PopCount");
        if (!v.IsZero())
        {
            mpz_abs(e.v, mv.v);
            CHECK(TrailingZeroCount(v) == (int64_t)mpz_scan1(e.v, 0), "TrailingZeroCount");
        }
    }
    CHECK(TrailingZeroCount(FullInt(0)) == 64 && PopCount(FullInt(-1)) == 64 && PopCount(FullInt(-2)) == 63 &&
          PopCount(FullInt(INT64_MIN)) == 1 && PopCount(-(FullInt(1) << 64)) == 64, "PopCount / TrailingZeroCount as C#");
    CHECK(!TestBit(FullInt(5), INT64_MAX) && TestBit(FullInt(-5), INT64_MAX), "TestBit far above");
    bool threw = false;
    try { (void)TestBit(FullInt(5), -1); } catch (const std::out_of_range&) { threw = true; }
    CHECK(threw, "TestBit negative index");
    threw = false;
    try { (void)SetBit(FullInt(5), INT32_MAX); } catch (const std::overflow_error&) { threw = true; }
    CHECK(threw, "SetBit too far");
}

// GMP's other integer functions against GMP itself
void GmpFunctionsAgainstGmp()
{
    using namespace fullnumerics;
    for (int i = 0; i < 400; i++)
    {
        FullInt a = RandomValue(1 + i % 40), b = RandomValue(1 + i % 7);
        if (i % 3 == 0) b = b << (int)(rng() % 130);
        if (b.IsZero()) b = FullInt(3);
        FullInt p = a * b;
        CHECK(DivExact(p, b) == a, "DivExact");
        Mpz mp, mb, e;
        ToMpz(p, mp.v);
        ToMpz(b, mb.v);
        mpz_divexact(e.v, mp.v, mb.v);
        CHECK(Same(DivExact(p, b), e.v), "DivExact against GMP");
    }
    for (int i = 0; i < 600; i++)
    {
        FullInt a = RandomValue(1 + i % 3), n = RandomValue(1 + i % 3);
        if (i % 5 == 0) n = n << (int)(rng() % 70);
        if (i % 50 == 0) n = FullInt(0);
        Mpz ma, mn;
        ToMpz(a, ma.v);
        ToMpz(n, mn.v);
        CHECK(KroneckerSymbol(a, n) == mpz_kronecker(ma.v, mn.v), "Kronecker");
    }
    for (int i = 0; i < 40; i++)
    {
        FullInt x = Abs(RandomValue(1 + i % 4)) + FullInt(3 + i);
        if (i < 20) x = FullInt(3 + i * 97);
        Mpz mx, e;
        ToMpz(x, mx.v);
        mpz_prevprime(e.v, mx.v);
        CHECK(Same(PrevProbablePrime(x), e.v), "PrevProbablePrime");
    }
    for (int n : {0, 1, 2, 3, 10, 63, 64, 93, 94, 100, 1000, 12345, 100000})
    {
        Mpz e;
        mpz_fib_ui(e.v, (unsigned long)n);
        CHECK(Same(Fibonacci(n), e.v), "Fibonacci");
        mpz_lucnum_ui(e.v, (unsigned long)n);
        CHECK(Same(Lucas(n), e.v), "Lucas");
        mpz_primorial_ui(e.v, (unsigned long)n);
        CHECK(Same(Primorial(n), e.v), "Primorial");
    }
    for (int i = 0; i < 200; i++)
    {
        FullInt f = RandomValue(1 + i % 2);
        if (Abs(f) <= FullInt(1)) f = FullInt(6);
        if (i % 10 == 0) f = FullInt(1) << (1 + i % 7);
        FullInt v = RandomValue(1 + i % 4) * Pow(f, (int)(rng() % (i % 5 == 0 ? 70 : 6)));
        Mpz mv, mf, e;
        ToMpz(v, mv.v);
        ToMpz(f, mf.v);
        int64_t count;
        FullInt r = RemoveFactor(v, f, count);
        mp_bitcnt_t want = mpz_remove(e.v, mv.v, mf.v);
        CHECK(Same(r, e.v) && count == (int64_t)want, "RemoveFactor");
    }
    for (int i = 0; i < 300; i++)
    {
        FullInt a = RandomValue(1 + i % 5), b = RandomValue(1 + i % 3);
        if (b.IsZero()) b = FullInt(-5);
        Mpz ma, mb, q, r;
        ToMpz(a, ma.v);
        ToMpz(b, mb.v);
        FullInt fr, fq = DivRem(a, b, RoundingMode::Floor, fr);
        mpz_fdiv_qr(q.v, r.v, ma.v, mb.v);
        CHECK(Same(fq, q.v) && Same(fr, r.v) && Same(Remainder(a, b, RoundingMode::Floor), r.v), "fdiv_qr");
        fq = DivRem(a, b, RoundingMode::Ceiling, fr);
        mpz_cdiv_qr(q.v, r.v, ma.v, mb.v);
        CHECK(Same(fq, q.v) && Same(fr, r.v), "cdiv_qr");
        FullInt c = i % 2 == 0 ? b * RandomValue(1 + i % 4) : a;
        Mpz mc;
        ToMpz(c, mc.v);
        CHECK(IsDivisible(c, b) == (mpz_divisible_p(mc.v, mb.v) != 0), "IsDivisible");
        FullInt d = RandomValue(1 + i % 4);
        Mpz md;
        ToMpz(d, md.v);
        mp_bitcnt_t h = mpz_hamdist(ma.v, md.v);
        int64_t fh = HammingDistance(a, d);
        CHECK(a.IsNegative() != d.IsNegative() ? fh == INT64_MAX : fh == (int64_t)h, "HammingDistance");
    }
    CHECK(IsDivisible(FullInt(0), FullInt(0)) && !IsDivisible(FullInt(5), FullInt(0)), "IsDivisible by 0");
}

void KernelVersionsCheck()
{
    using fullnumerics::Tuning;
    std::string sec = Tuning::Section();
    for (const auto& s : Tuning::Settings())
    {
        if (s.Names == nullptr) continue;
        CHECK(s.Value() == fullnumerics::KernelChoice::Auto, std::string("auto by default: ") + s.Name);
        for (int v = s.Min; v <= s.Max; v++)
        {
            std::string name = Tuning::Format(s, v), error;
            bool ok = Tuning::SetText(s.Name, name, &error);
            bool loads = Tuning::LoadText("[" + sec + "]\n" + s.Name + " = " + name + "\n");
            CHECK(ok == loads, std::string(s.Name) + " = " + name + ": SetText and LoadText agree");
            if (!ok)
            {
                CHECK(error.find("not available") != std::string::npos, std::string(s.Name) + " = " + name + ": " + error);
                continue;
            }
            CHECK(s.Value() == v, std::string(s.Name) + " = " + name);
            for (int n : { 1, 2, 3, 5, 8, 17, 40, 130 })
                CheckPair(RandomValue(2 * n + 3), RandomValue(n));
        }
        s.SetValue(fullnumerics::KernelChoice::Auto);
    }
    std::string error;
    CHECK(!Tuning::SetText("kmul", "fast", &error) && error.find("fast") != std::string::npos, "kmul = fast: " + error);
}

// Tuning: the settings by name, the profile text, Save keeping the other sections, refusals
void TuningCheck()
{
    using fullnumerics::Tuning;
    CHECK(Tuning::EnvironmentError().empty(), "FULLINT_PROFILE refused: " + Tuning::EnvironmentError());
    CHECK(!Tuning::CpuId().empty(), "CpuId");
    std::printf("CPU: %s, family '%s', section %s\n", Tuning::CpuId().c_str(), Tuning::Family(), Tuning::Section());
    std::string defaultPath = Tuning::DefaultProfilePath();   // FULLINT_PROFILE=auto's file
    std::printf("default profile path: %s\n", defaultPath.empty() ? "(none)" : defaultPath.c_str());
    CHECK(!defaultPath.empty() && defaultPath.ends_with("fullint.profile")
          && (defaultPath[0] == '/' || (defaultPath.size() > 2 && defaultPath[1] == ':')), "DefaultProfilePath: " + defaultPath);
    int strong = Tuning::StrongCore();
    std::printf("strong core: %d\n", strong);
    CHECK(strong >= -1 && strong < 4096, "StrongCore");
#if defined(_WIN32) || defined(__linux__)
    CHECK(strong >= 0, "StrongCore: an answer where there is affinity");
#endif

    // every setting: Get matches the variable, Set checks the range
    for (const auto& s : Tuning::Settings())
    {
        int v = -1;
        CHECK(Tuning::Get(s.Name, v) && v == s.Value(), std::string("Get ") + s.Name);
        CHECK(s.Value() >= s.Min && s.Value() <= s.Max, std::string("default in range ") + s.Name);
        int saved = s.Value();
        CHECK(!Tuning::Set(s.Name, s.Min - 1) && s.Value() == saved, std::string("Set below the range ") + s.Name);
        CHECK(Tuning::Set(s.Name, s.Min) && s.Value() == s.Min, std::string("Set ") + s.Name);
        s.SetValue(saved);
    }
    int v;
    CHECK(!Tuning::Get("nosuch", v) && !Tuning::Set("nosuch", 1), "unknown name");

    // the profile: the own section applies, the others and unknown names are skipped
    std::string sec = Tuning::Section();
    int kara = fullnumerics::Karatsuba::Threshold, toom3 = fullnumerics::Karatsuba::Toom3Threshold;
    std::string text = "# test\ncpu = " + Tuning::CpuId() + "\n\n[net-x64]\nkara = 999\n\n[" + sec
        + "]\nkara = 33   # comment\ntoom3=301\nfuture = 5\n";
    std::string error;
    CHECK(Tuning::LoadText(text, &error), "LoadText: " + error);
    CHECK(fullnumerics::Karatsuba::Threshold == 33 && fullnumerics::Karatsuba::Toom3Threshold == 301, "LoadText applies its section");

    // the products stay right with the loaded thresholds
    for (int n : { 40, 400, 1000 })
        CheckPair(RandomValue(n), RandomValue(n));

    // refused as a whole: out of range, not a number, another CPU, a broken line
    CHECK(!Tuning::LoadText("[" + sec + "]\nkara = 40\ntoom3 = 1\n", &error) && fullnumerics::Karatsuba::Threshold == 33, "out of range refuses all");
    CHECK(!Tuning::LoadText("[" + sec + "]\nkara = 4x\n", &error), "not a number");
    if (Tuning::CpuId() != "unknown")
        CHECK(!Tuning::LoadText("cpu = Some Other CPU\n[" + sec + "]\nkara = 40\n", &error) && fullnumerics::Karatsuba::Threshold == 33, "another CPU");
    CHECK(!Tuning::LoadText("[" + sec + "]\nkara\n", &error), "a line without =");

    // Save: the own section rewritten, the others kept; then Load gives the same values
    const char* path = "fullint_tuning_test.profile";
    {
        std::ofstream f(path, std::ios::binary);
        f << "# mine\ncpu = " << Tuning::CpuId() << "\n\n[net-x64]\nkara = 64   # keep\n\n[" << sec << "]\nkara = 7\n";
    }
    CHECK(Tuning::Save(path, &error), "Save: " + error);
    std::string saved;
    {
        std::ifstream f(path, std::ios::binary);
        saved.assign(std::istreambuf_iterator<char>(f), std::istreambuf_iterator<char>());
    }
    CHECK(saved.find("# mine") != std::string::npos && saved.find("kara = 64   # keep") != std::string::npos, "Save keeps the other sections");
    CHECK(saved.find("kara = 7") == std::string::npos && saved.find("kara = 33") != std::string::npos, "Save rewrites its own section");
    fullnumerics::Karatsuba::Threshold = kara;
    fullnumerics::Karatsuba::Toom3Threshold = toom3;
    CHECK(Tuning::Load(path, &error) && fullnumerics::Karatsuba::Threshold == 33 && fullnumerics::Karatsuba::Toom3Threshold == 301, "Load after Save: " + error);
    std::remove(path);
    CHECK(!Tuning::Load(path, &error), "Load: no file");

    fullnumerics::Karatsuba::Threshold = kara;
    fullnumerics::Karatsuba::Toom3Threshold = toom3;

    // the tuner, one setting, quick: it runs, the value stays in range, its own check passes
    Tuning::TuneOptions options;
    options.Quick = true;
    options.Only = { "kara" };
    int lines = 0;
    options.Log = [&](const std::string&) { lines++; };
    CHECK(Tuning::Tune(options, &error), "Tune: " + error);
    CHECK(lines > 2, "Tune logs");
    CHECK(fullnumerics::Karatsuba::Threshold >= 2, "Tune: kara in range");
    fullnumerics::Karatsuba::Threshold = kara;

    // EnsureProfile: tunes and saves when there is no profile of this CPU with this section, loads
    // one that is there, replaces another CPU's, keeps another library's section, refuses a broken one
    {
        std::vector<int> values;
        for (const auto& s : Tuning::Settings()) values.push_back(s.Value());
        auto read = [&] {
            std::ifstream f(path, std::ios::binary);
            return std::string(std::istreambuf_iterator<char>(f), std::istreambuf_iterator<char>());
        };
        auto write = [&](const std::string& text) { std::ofstream(path, std::ios::binary | std::ios::trunc) << text; };
        Tuning::TuneOptions quick;
        quick.Quick = true;
        quick.LargeCheck = false;
        quick.Only = { "kara" };
        std::string own = std::string("[") + sec + "]";
        bool tuned = false;
        std::remove(path);
        CHECK(Tuning::EnsureProfile(path, quick, &tuned, &error) && tuned, "EnsureProfile, no file: " + error);
        CHECK(read().find(own) != std::string::npos, "EnsureProfile saved the section");
        fullnumerics::Karatsuba::Threshold = 7;
        CHECK(Tuning::EnsureProfile(path, quick, &tuned, &error) && !tuned, "EnsureProfile, a profile: " + error);
        CHECK(fullnumerics::Karatsuba::Threshold != 7, "EnsureProfile loaded it");
        if (Tuning::CpuId() != "unknown")
        {
            write("cpu = Some Other CPU\n" + own + "\nkara = 40\n");
            CHECK(Tuning::EnsureProfile(path, quick, &tuned, &error) && tuned, "EnsureProfile, another CPU: " + error);
            CHECK(read().find("Some Other CPU") == std::string::npos && read().find(own) != std::string::npos, "another CPU's replaced");
        }
        // the section's version: another one's (or none: written before versions were) tuned again
        CHECK(read().find(std::string("version = ") + Tuning::LibraryVersion()) != std::string::npos, "the section records the version");
        for (std::string stale : { std::string(), std::string("version = 0.0.1\n") })
        {
            write("cpu = " + Tuning::CpuId() + "\n" + own + "\n" + stale + "kara = 40\n");
            CHECK(Tuning::EnsureProfile(path, quick, &tuned, &error) && tuned, "EnsureProfile, another version's section: tuned " + stale + error);
        }
        CHECK(Tuning::EnsureProfile(path, quick, &tuned, &error) && !tuned, "EnsureProfile, this version's section: loaded " + error);
        write("cpu = " + Tuning::CpuId() + "\n[net-other]\nkara = 24\n");
        CHECK(Tuning::EnsureProfile(path, quick, &tuned, &error) && tuned, "EnsureProfile, no own section: " + error);
        CHECK(read().find("[net-other]") != std::string::npos && read().find(own) != std::string::npos, "the other section kept");
        write("[broken\n");
        CHECK(!Tuning::EnsureProfile(path, quick, &tuned, &error) && !tuned && read() == "[broken\n", "EnsureProfile, broken: refused");
        std::remove(path);
        size_t i = 0;
        for (const auto& s : Tuning::Settings()) s.SetValue(values[i++]);
    }

    // EnsureProfileInBackground: the tuner on its own thread and its own snapshot while this one
    // computes (checked against GMP throughout); the tuned values applied and saved at the end, a
    // second call loads them at once
    {
        std::vector<int> values;
        for (const auto& s : Tuning::Settings()) values.push_back(s.Value());
        Tuning::TuneOptions quick;
        quick.Quick = true;
        quick.LargeCheck = false;
        quick.Only = { "kara", "toom3", "bz" };
        std::remove(path);
        auto tuning = Tuning::EnsureProfileInBackground(path, quick);
        int checks = 0, wrong = 0;
        while (checks < 20 || tuning.wait_for(std::chrono::seconds(0)) != std::future_status::ready)
        {
            FullInt a = RandomValue(1 + (int)(rng() % 400)), b = RandomValue(1 + (int)(rng() % 300));
            if (b.IsZero()) continue;
            Mpz ma, mb, e;
            ToMpz(a, ma.v);
            ToMpz(b, mb.v);
            mpz_mul(e.v, ma.v, mb.v);
            if (!Same(a * b, e.v)) wrong++;
            mpz_tdiv_q(e.v, ma.v, mb.v);
            if (!Same(a / b, e.v)) wrong++;
            mpz_tdiv_r(e.v, ma.v, mb.v);
            if (!Same(a % b, e.v)) wrong++;
            checks++;
        }
        CHECK(wrong == 0, "products / quotients / remainders while tuning in the background");
        CHECK(tuning.get(), "tuned in the background");
        std::ifstream f(path, std::ios::binary);
        std::string text((std::istreambuf_iterator<char>(f)), std::istreambuf_iterator<char>());
        f.close();
        CHECK(text.find(std::string("[") + sec + "]") != std::string::npos, "the background tuning saved the section");
        auto again = Tuning::EnsureProfileInBackground(path, quick);
        CHECK(again.wait_for(std::chrono::seconds(0)) == std::future_status::ready && !again.get(), "a profile: loaded at once");
        std::printf("tuning in the background: %d checks meanwhile\n", checks);
        std::remove(path);
        size_t i = 0;
        for (const auto& s : Tuning::Settings()) s.SetValue(values[i++]);
    }
}

int main()
{
    const int sizes[] = { 1, 2, 3, 4, 5, 8, 17, 63, 64, 65, 100, 255, 256, 300, 700, 1500 };

    EdgeCases();
    ParityHelpers();
    GcdAgainstGmp();
    HalfGcdAgainstGmp();
    ModPowAgainstGmp();
    WordOpsAgainstGmp();
    DecimalDigitsAgainstGmp();
    RoundingAgainstGmp();
    SqrtAgainstGmp();
    ExtendedGcdAgainstGmp();
    AliasedOutputs();
    ShippedPathsAndThreads();
    BitsAgainstGmp();
    GmpFunctionsAgainstGmp();
    RootAgainstGmp();
    PrimesAgainstGmp();
    SubCmpNKernel();
    CompareKernels();
    MultiplyThresholds();
    FftProducts();
    DivideThresholds();
    NewtonDivide();
    QuotientOnly();
    MultiplyModCheck();
    SquaresCheck();
    MultiplyLowCheck();
    MultiplyHighCheck();
    NttCheck();
    NttWrapCheck();
    NttTftCheck();
    InPlaceApi();
    AndLeadingZeros();
    AddSubIntoShapes();
    ShiftLeftIntoAll();
    ShiftIntoLengths();
    ParseShapes();
    ToStringShapes();
    DecimalByHalves();
    ApiChecks();
    TuningCheck();
    KernelVersionsCheck();

    for (int sa : sizes)
        for (int sb : sizes)
            for (int rep = 0; rep < 3; rep++)
                CheckPair(RandomValue(sa), RandomValue(sb));

    for (int s : sizes)
        for (int rep = 0; rep < 4; rep++)
            CheckSingle(RandomValue(s));
    CheckSingle(FullInt(0));
    CheckPair(FullInt(0), RandomValue(3));
    CheckPair(RandomValue(3), FullInt(0));

    std::printf("%s: %ld checks, %d failed\n", failures ? "FAILED" : "OK", checks, failures);
    return failures ? 1 : 0;
}
