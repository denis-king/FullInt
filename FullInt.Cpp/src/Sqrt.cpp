// The integer square root with the remainder, as FullInt.Core/FullInt.Sqrt.cs: Zimmermann's
// recursive square root (Brent and Zimmermann, Modern Computer Arithmetic, Algorithm 1.12), split
// by words. The value is shifted left by an even number of bits to 2k words with the top word at
// least β/4 (Zimmermann's condition); then for h = k - floor(k / 2) words of the root's top half
// and l = floor(k / 2): n = top·β^(2l) + a1·β^l + a0; (s', r') = SqrtRem(top);
// (q, u) = DivRem(r'·β^l + a1, 2s'); s = s'·β^l + q, r = u·β^l + a0 - q² - the parts and the sums
// are copies of words (r'·β^l + a1 is r' and a1 side by side), no shifts or additions.
// s is at most one too big (one correction).
#include <fullnumerics/FullInt.h>
#include <fullnumerics/FullHelper.h>

#include <cmath>
#include <cstdint>
#include <stdexcept>
#include <vector>
#include <algorithm>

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

// hi·β^k + lo for lo < β^k (lo's words placed below hi's): a copy, no shift or addition
FullInt Concat(const FullInt& hi, const FullInt& lo, size_t k)
{
    auto h = hi.Words();
    auto l = lo.Words();
    if (hi.IsZero()) return lo;
    uint64_t stack[64];
    std::vector<uint64_t> heap;
    size_t n = h.size() + k;
    uint64_t* w = n <= 64 ? stack : (heap.resize(n), heap.data());
    size_t ln = lo.IsZero() ? 0 : l.size();   // zero is one zero word
    std::copy(h.begin(), h.end(), w);
    std::fill(w + h.size(), w + n - ln, 0);
    std::copy(l.begin(), l.begin() + ln, w + n - ln);
    return FullInt(false, CSpan(w, n));
}

FullInt Part(CSpan w, size_t from, size_t count) { return FullInt(false, w.subspan(from, count)); }

// n = 2·k words exactly, the top word at least 2^62 (β/4): Zimmermann's condition
FullInt Rec(const FullInt& n, size_t k, FullInt& r)
{
    if (k == 1) return Base128(n, r);
    auto w = n.Words();
    size_t l = k / 2, h = k - l;
    FullInt r1, s1 = Rec(Part(w, 0, 2 * h), h, r1);
    FullInt u, q = DivRem(Concat(r1, Part(w, 2 * h, l), l), s1 << 1, u);
    FullInt s = q.Length() <= l ? Concat(s1, q, l) : (s1 << static_cast<int>(64 * l)) + q;
    r = Concat(u, Part(w, 2 * h + l, l), l) - q * q;
    if (r.IsNegative())   // at most one too big: (s - 1)² = s² - 2s + 1
    {
        r += (s << 1) - 1;
        s -= 1;
    }
    return s;
}

// any value >= 0: shifted left by an even 2c so that it fills 2k words with the top word at
// least 2^62; the root of that, shifted right by c, is the root; the remainder again from it
FullInt SqrtRem(const FullInt& value, FullInt* remainder)
{
    if (value.Length() <= 2)
    {
        FullInt r, s = Base128(value, r);
        if (remainder) *remainder = std::move(r);
        return s;
    }
    int64_t b = value.GetBitLength();
    int64_t t = (b + 127) / 128 * 128;    // 2k words
    int64_t shift = (t - b) & ~int64_t(1);   // even; the top word keeps one of its top two bits
    FullInt r, s = Rec(shift ? value << static_cast<int>(shift) : value, static_cast<size_t>(t / 128), r);
    if (shift == 0)
    {
        if (remainder) *remainder = std::move(r);
        return s;
    }
    s >>= static_cast<int>(shift / 2);
    if (remainder) *remainder = value - s * s;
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
    return SqrtRem(value, &remainder);
}

FullInt IntegerSqrt(const FullInt& value)
{
    if (value.IsNegative()) throw std::out_of_range("The square root of a negative value.");
    return SqrtRem(value, nullptr);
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
