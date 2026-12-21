// The integer square root with the remainder, as FullInt.Core/FullInt.Sqrt.cs: Zimmermann's
// recursive square root (Brent and Zimmermann, Modern Computer Arithmetic, Algorithm 1.12), split
// by bits. For n bits and l = floor((n + 1) / 4): n = top·2^(2l) + a1·2^l + a0;
// (s', r') = SqrtRem(top); (q, u) = DivRem(r'·2^l + a1, 2s'); s = s'·2^l + q, r = u·2^l + a0 - q².
// top >= 2^(2l-2) (Zimmermann's condition a3 >= b/4), so s is at most one too big; the corrections run in loops, so a
// wrong estimate costs time, never the result.
#include <fullnumerics/FullInt.h>
#include <fullnumerics/FullHelper.h>

#include <cmath>
#include <cstdint>
#include <stdexcept>

namespace fullnumerics
{

namespace
{

// floor(sqrt(v)) of a word: the double's root, then exact steps
uint64_t Sqrt64(uint64_t v)
{
    uint64_t s = static_cast<uint64_t>(std::sqrt(static_cast<double>(v)));
    if (s > UINT32_MAX) s = UINT32_MAX;
    while (s * s > v) s--;
    while (s < UINT32_MAX && (s + 1) * (s + 1) <= v) s++;
    return s;
}

// floor(sqrt(hi·2^64 + lo)), hi != 0, and the remainder: the double's root (off by about 2^11),
// one step from the exact difference (off by one or two), then exact steps
uint64_t Sqrt128(uint64_t hi, uint64_t lo, uint64_t* rh, uint64_t* rl)
{
    double sd = std::sqrt(static_cast<double>(hi) * 18446744073709551616.0 + static_cast<double>(lo));
    uint64_t s = sd >= 18446744073709551615.0 ? UINT64_MAX : static_cast<uint64_t>(sd);
    uint64_t ql, qh = FullHelper::BigMul(s, s, &ql);
    double diff = qh < hi || (qh == hi && ql <= lo)
        ? static_cast<double>(hi - qh - (lo < ql ? 1 : 0)) * 18446744073709551616.0 + static_cast<double>(lo - ql)
        : -(static_cast<double>(qh - hi - (ql < lo ? 1 : 0)) * 18446744073709551616.0 + static_cast<double>(ql - lo));
    int64_t step = static_cast<int64_t>(diff / (2.0 * static_cast<double>(s)));
    if (step > 0) s = s > UINT64_MAX - static_cast<uint64_t>(step) ? UINT64_MAX : s + static_cast<uint64_t>(step);
    else if (step < 0) s -= static_cast<uint64_t>(-step);
    for (;;)
    {
        qh = FullHelper::BigMul(s, s, &ql);
        if (qh > hi || (qh == hi && ql > lo)) s--;
        else break;
    }
    while (s != UINT64_MAX)
    {
        uint64_t t = s + 1, tl, th = FullHelper::BigMul(t, t, &tl);
        if (th > hi || (th == hi && tl > lo)) break;
        s = t;
        qh = th;
        ql = tl;
    }
    *rl = lo - ql;
    *rh = hi - qh - (lo < ql ? 1 : 0);
    return s;
}

FullInt Base128(const FullInt& n, FullInt& r)
{
    auto w = n.Words();
    uint64_t lo = w[w.size() - 1], hi = w.size() > 1 ? w[0] : 0;
    if (hi == 0)
    {
        uint64_t s1 = Sqrt64(lo);
        r = FullInt(lo - s1 * s1);
        return FullInt(s1);
    }
    uint64_t rh, rl, s = Sqrt128(hi, lo, &rh, &rl);
    const uint64_t rw[2] = {rh, rl};
    r = FullInt(false, CSpan(rw, 2));
    return FullInt(s);
}

FullInt Rec(const FullInt& n, FullInt& r)
{
    int64_t bits = n.GetBitLength();
    if (bits <= 128) return Base128(n, r);
    int l = static_cast<int>((bits + 1) / 4);
    FullInt t = n >> l, top = t >> l;
    FullInt a1 = t - (top << l), a0 = n - (t << l);
    FullInt r1, s1 = Rec(top, r1);
    FullInt u, q = DivRem((r1 << l) + a1, s1 << 1, u);
    FullInt s = (s1 << l) + q;
    r = (u << l) + a0 - q * q;
    while (r.IsNegative())   // (s - 1)² = s² - 2s + 1
    {
        r += (s << 1) - 1;
        s -= 1;
    }
    while (r > (s << 1))   // r >= 2s + 1: (s + 1)² still fits
    {
        s += 1;
        r -= (s << 1) - 1;
    }
    return s;
}

constexpr uint64_t SquaresMod64 = 0x0202021202030213ull;   // bit k: k is a square mod 64

bool IsSquareMod(uint64_t r, uint64_t m)
{
    uint64_t x = r % m;
    for (uint64_t i = 0; i < m; i++)
        if (i * i % m == x) return true;
    return false;
}

}  // namespace

FullInt IntegerSqrtRem(const FullInt& value, FullInt& remainder)
{
    if (value.IsNegative()) throw std::out_of_range("The square root of a negative value.");
    return Rec(value, remainder);
}

FullInt IntegerSqrt(const FullInt& value)
{
    FullInt r;
    return IntegerSqrtRem(value, r);
}

bool IsPerfectSquare(const FullInt& value)
{
    if (value.IsNegative()) return false;
    if (value.IsZero()) return true;
    auto w = value.Words();
    if (((SquaresMod64 >> (w[w.size() - 1] & 63)) & 1) == 0) return false;
    uint64_t r = DivRem(nullptr, value, uint64_t(45045));   // 9·5·7·11·13
    if (!IsSquareMod(r, 9) || !IsSquareMod(r, 5) || !IsSquareMod(r, 7) || !IsSquareMod(r, 11) || !IsSquareMod(r, 13)) return false;
    FullInt rem;
    (void)IntegerSqrtRem(value, rem);
    return rem.IsZero();
}

}  // namespace fullnumerics
