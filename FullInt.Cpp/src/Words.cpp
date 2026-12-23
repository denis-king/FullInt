// The one-word operations (a number by a uint64_t), as FullInt.Core/FullIntEngine.Words.cs: the
// product from the lowest word up, the quotient from the top word down through the normalized
// divisor's reciprocal (one product a word instead of a 128 / 64 division).
#include <fullnumerics/FullInt.h>
#include <fullnumerics/FullHelper.h>
#include <fullnumerics/FullIntCore.h>

#include <algorithm>
#include <bit>
#include <cstdint>
#include <stdexcept>

namespace fullnumerics
{

namespace
{

// (u1:u0) / d, u1 < d, d normalized, v = floor((2^128 - 1) / d) - 2^64 (Möller and Granlund)
inline uint64_t Div2By1(uint64_t u1, uint64_t u0, uint64_t d, uint64_t v, uint64_t* r)
{
    uint64_t q0, q1 = FullHelper::BigMul(v, u1, &q0);
    q0 += u0;
    q1 += u1 + (q0 < u0) + 1;
    uint64_t rr = u0 - q1 * d;
    if (rr > q0)
    {
        q1--;
        rr += d;
    }
    if (rr >= d)   // rare
    {
        q1++;
        rr -= d;
    }
    *r = rr;
    return q1;
}

// a / d by words, top first, into q (q may be a, or null: the remainder only)
uint64_t DivRemWords(const uint64_t* a, size_t n, uint64_t d, uint64_t* q)
{
    uint64_t r = 0;
    if (n < 3)   // the reciprocal costs about one division
    {
        for (size_t i = 0; i < n; i++)
        {
            uint64_t qi = FullHelper::Div128(r, a[i], d, &r);
            if (q) q[i] = qi;
        }
        return r;
    }
    int s = std::countl_zero(d);
    uint64_t dn = d << s, v = FullHelper::Div128(~dn, ~0ull, dn, &r);
    r = 0;
    for (size_t i = 0; i < n; i++)
    {
        uint64_t w = a[i];
        uint64_t u1 = s == 0 ? r : (r << s) | (w >> (64 - s));
        uint64_t rn, qi = Div2By1(u1, w << s, dn, v, &rn);
        if (q) q[i] = qi;
        r = rn >> s;
    }
    return r;
}

// |a| mod d alone by folding: four words at a time through the precomputed B^k mod d (B = 2^64),
// the partial remainder kept in two words - five independent products a step, no division in the
// loop (Möller and Granlund's method). The two words hold the sum while 5·d + 1 <= B: d < 2^61.
constexpr size_t FoldFrom = 16;       // the folding: its five setup divisions pay off from about here
constexpr size_t KernelFrom = 4;      // the quotient kernel from this many words (not in place)
constexpr size_t MulKernelFrom = 12;  // the product kernel (below, its call costs more than the loop)
constexpr size_t ScratchWords = 256;  // a scratch quotient on the stack up to this length

uint64_t ModWords(const uint64_t* a, size_t n, uint64_t d)
{
    bool fold = n >= FoldFrom && d < (1ull << 61);
    if (!fold)
    {
        if (n < KernelFrom || n > ScratchWords) return DivRemWords(a, n, d, nullptr);
        uint64_t q[ScratchWords], r;   // the division kernel, the quotient dropped
        FullIntCore::Div(CSpan(a, n), d, Span(q, n), &r);
        return r;
    }
    uint64_t p[6];   // p[k] = B^k mod d
    p[0] = 1;
    FullHelper::Div128(1, 0, d, &p[1]);
    for (int k = 2; k <= 5; k++) FullHelper::Div128(p[k - 1], 0, d, &p[k]);
    uint64_t r1 = a[0], r0 = a[1];   // the top two words as they are
    size_t i = 2;
    // (r1:r0)·B^4 + a[i..i+4): five products, summed in two words
    for (; n - i >= 4; i += 4)
    {
        uint64_t l0, h0 = FullHelper::BigMul(r1, p[5], &l0);
        uint64_t l1, h1 = FullHelper::BigMul(r0, p[4], &l1);
        uint64_t l2, h2 = FullHelper::BigMul(a[i], p[3], &l2);
        uint64_t l3, h3 = FullHelper::BigMul(a[i + 1], p[2], &l3);
        uint64_t l4, h4 = FullHelper::BigMul(a[i + 2], p[1], &l4);
        uint64_t s0 = l0 + l1, s1 = h0 + h1 + (s0 < l1);
        s0 += l2; s1 += h2 + (s0 < l2);
        s0 += l3; s1 += h3 + (s0 < l3);
        s0 += l4; s1 += h4 + (s0 < l4);
        s0 += a[i + 3]; s1 += s0 < a[i + 3];
        r1 = s1;
        r0 = s0;
    }
    for (; i < n; i++)   // the last words one at a time: (r1:r0)·B + a[i]
    {
        uint64_t l0, h0 = FullHelper::BigMul(r1, p[2], &l0);
        uint64_t l1, h1 = FullHelper::BigMul(r0, p[1], &l1);
        uint64_t s0 = l0 + l1, s1 = h0 + h1 + (s0 < l1);
        s0 += a[i]; s1 += s0 < a[i];
        r1 = s1;
        r0 = s0;
    }
    uint64_t r;
    FullHelper::Div128(r1 % d, r0, d, &r);
    return r;
}

} // namespace

void detail::FullIntEngine::multWordInto(FullInt& result, const FullInt& value, uint64_t w)
{
    CSpan a = value.Words();
    size_t n = a.size();
    if (w == 0 || value.IsZero())
    {
        result.Prepare(1)[0] = 0;
        result.Normalize(false);
        return;
    }
    bool negative = value.neg_;
    if (&result == &value)
    {
        // in its own buffer: the product one word wider, ending where the number ends
        if (result.off_ == 0)
        {
            if (result.cap_ < n + 1)
            {
                result = mult(value, FullInt(w));
                return;
            }
            uint64_t* base = result.Base();
            std::copy_backward(base, base + n, base + n + 1);
            result.off_ = 1;
        }
        uint64_t* p = result.Base() + result.off_;   // a's words; the product's from p - 1
        uint64_t c = 0;
        for (size_t j = n; j-- > 0;)
        {
            uint64_t lo, hi = FullHelper::BigMul(p[j], w, &lo);
            lo += c;
            hi += lo < c;
            p[j] = lo;
            c = hi;
        }
        p[-1] = c;
        result.off_--;
        result.size_ = uint32_t(n + 1);
        result.Normalize(negative);
        return;
    }
    uint64_t* r = result.Prepare(uint32_t(n + 1));
    if (n >= MulKernelFrom)   // the multiplication kernel with a one-word operand
    {
        FullIntCore::Mult(a, CSpan(&w, 1), Span(r, n + 1));
        result.Normalize(negative);
        return;
    }
    uint64_t c = 0;
    for (size_t j = n; j-- > 0;)
    {
        uint64_t lo, hi = FullHelper::BigMul(a[j], w, &lo);
        lo += c;
        hi += lo < c;
        r[j + 1] = lo;
        c = hi;
    }
    r[0] = c;
    result.Normalize(negative);
}

uint64_t detail::FullIntEngine::divRemWordInto(FullInt* quotient, const FullInt& value, uint64_t d)
{
    if (d == 0) throw std::domain_error("division by zero");
    CSpan a = value.Words();
    bool negative = value.neg_;
    if (!quotient) return ModWords(a.data(), a.size(), d);
    if (quotient == &value)   // in place: each word read before its place is written
    {
        uint64_t* p = quotient->Base() + quotient->off_;
        uint64_t r = DivRemWords(p, a.size(), d, p);
        quotient->Normalize(negative);
        return r;
    }
    uint32_t n = uint32_t(a.size());
    uint64_t* q = quotient->Prepare(n);
    uint64_t r;
    if (n >= KernelFrom) FullIntCore::Div(a, d, Span(q, n), &r);   // the division kernel
    else r = DivRemWords(a.data(), n, d, q);
    quotient->Normalize(negative);
    return r;
}

} // namespace fullnumerics
