// The integer square root with the remainder, as FullInt.Core/FullInt.Sqrt.cs: Zimmermann's
// recursive square root (Brent and Zimmermann, Modern Computer Arithmetic, Algorithm 1.12), split
// by words. The value is shifted left by an even number of bits to 2k words with the top word at
// least β/4 (Zimmermann's condition); then for h = k - floor(k / 2) words of the root's top half
// and l = floor(k / 2): n = top·β^(2l) + a1·β^l + a0; (s', r') = SqrtRem(top);
// (q, u) = DivRem(r'·β^l + a1, 2s'); s = s'·β^l + q, r = u·β^l + a0 - q² - the parts and the sums
// are copies of words (r'·β^l + a1 is r' and a1 side by side), no shifts or additions.
// s is at most one too big (one correction). Roots of up to 64 words run on word arrays (the
// square and the division by the kernels): FullInt in between cost more than the arithmetic there.
#include <fullnumerics/FullInt.h>
#include <fullnumerics/FullHelper.h>
#include <fullnumerics/FullIntCore.h>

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

// ---- the same recursion on words for roots of up to WordsUpTo words (no FullInt in between: at
// these lengths the operations' overhead was most of the time). Low word first in this part. ----

constexpr size_t WordsUpTo = 64;
using W = uint64_t;

W AddN(W* r, const W* a, const W* b, size_t n)   // r may be a or b; the carry out
{
    unsigned char c = 0;
    for (size_t i = 0; i < n; i++) r[i] = FullHelper::AddC(a[i], b[i], c);
    return c;
}

W SubN(W* r, const W* a, const W* b, size_t n)   // the borrow out
{
    W br = 0;
    for (size_t i = 0; i < n; i++)
    {
        W x = a[i], y = b[i], t = x - y, u = t - br;
        br = (x < y) | (t < br);
        r[i] = u;
    }
    return br;
}

W Add1(W* r, size_t n, W v)   // r += v in place, the carry out
{
    for (size_t i = 0; i < n && v; i++)
    {
        r[i] += v;
        v = r[i] < v;
    }
    return v;
}

W Sub1(W* r, size_t n, W v)   // r -= v in place, the borrow out
{
    for (size_t i = 0; i < n && v; i++)
    {
        W x = r[i];
        r[i] = x - v;
        v = x < v;
    }
    return v;
}

void MulW(W* r, const W* a, size_t an, const W* b, size_t bn)   // r: an + bn words, apart from a, b
{
    std::fill(r, r + an + bn, W(0));
    for (size_t j = 0; j < bn; j++)
    {
        W c = 0;
        for (size_t i = 0; i < an; i++)
        {
            W lo, hi = FullHelper::BigMul(a[i], b[j], &lo);
            lo += c;
            hi += lo < c;
            W t = r[i + j] + lo;
            hi += t < lo;
            r[i + j] = t;
            c = hi;
        }
        r[an + j] = c;
    }
}

// q = num / d, the remainder in num's low dn words (Knuth's algorithm D): nn >= dn words, d's top
// word not 0; q gets nn - dn + 1 words
void DivRemW(W* q, W* num, size_t nn, const W* d, size_t dn)
{
    if (dn == 1)
    {
        W rem = 0;
        for (size_t i = nn; i-- > 0;) q[i] = FullHelper::Div128(rem, num[i], d[0], &rem);
        num[0] = rem;
        return;
    }
    W dv[2 * WordsUpTo + 2], un[2 * WordsUpTo + 4];
    int s = FullHelper::LeadingZeroCount(d[dn - 1]);
    for (size_t i = dn; i-- > 0;) dv[i] = s ? (d[i] << s) | (i ? d[i - 1] >> (64 - s) : 0) : d[i];
    un[nn] = s ? num[nn - 1] >> (64 - s) : 0;
    for (size_t i = nn; i-- > 0;) un[i] = s ? (num[i] << s) | (i ? num[i - 1] >> (64 - s) : 0) : num[i];
    W dtop = dv[dn - 1], dnext = dv[dn - 2];
    for (size_t j = nn - dn + 1; j-- > 0;)
    {
        W top = un[j + dn], next = un[j + dn - 1], qhat, rhat;
        bool refine = true;
        if (top >= dtop)   // top == dtop: the estimate β - 1
        {
            qhat = ~W(0);
            rhat = next + dtop;
            refine = rhat >= next;   // no overflow
        }
        else qhat = FullHelper::Div128(top, next, dtop, &rhat);
        while (refine)
        {
            W lo, hi = FullHelper::BigMul(qhat, dnext, &lo);
            if (hi < rhat || (hi == rhat && lo <= un[j + dn - 2])) break;
            qhat--;
            W old = rhat;
            rhat += dtop;
            refine = rhat >= old;
        }
        W carry = 0, borrow = 0;
        for (size_t i = 0; i < dn; i++)
        {
            W lo, hi = FullHelper::BigMul(qhat, dv[i], &lo);
            lo += carry;
            hi += lo < carry;
            carry = hi;
            W x = un[i + j], t = x - lo, u = t - borrow;
            borrow = (x < lo) | (t < borrow);
            un[i + j] = u;
        }
        W x = un[j + dn], t = x - carry, u = t - borrow;
        un[j + dn] = u;
        if ((x < carry) | (t < borrow))   // qhat one too big (rare): add d back
        {
            qhat--;
            unsigned char c = 0;
            for (size_t i = 0; i < dn; i++) un[i + j] = FullHelper::AddC(un[i + j], dv[i], c);
            un[j + dn] += c;
        }
        q[j] = qhat;
    }
    for (size_t i = 0; i < dn; i++) num[i] = s ? (un[i] >> s) | (un[i + 1] << (64 - s)) : un[i];
}

// the kernels (FullIntCore: most significant word first) on these low-word-first arrays: the words
// turned around (k words against the k² of the operation)
void SqrK(W* r, const W* a, size_t n)   // r: 2n words
{
    if (n <= 3)   // short: inline, no call
    {
        MulW(r, a, n, a, n);
        return;
    }
    W x[WordsUpTo + 2], y[2 * WordsUpTo + 4];
    for (size_t i = 0; i < n; i++) x[i] = a[n - 1 - i];
    FullIntCore::Sqr(CSpan(x, n), Span(y, 2 * n));
    for (size_t i = 0; i < 2 * n; i++) r[i] = y[2 * n - 1 - i];
}

void DivRemK(W* q, W* num, size_t nn, const W* d, size_t dn)   // the contract of DivRemW
{
    size_t full = nn;   // the kernels take a dividend without zero words on top (the baseline's div
    while (nn > dn && num[nn - 1] == 0) nn--;   // would overflow): those quotient words are 0
    std::fill(q + (nn - dn + 1), q + (full - dn + 1), W(0));
    if (dn <= 4 || nn == dn)   // short: inline, no call
    {
        DivRemW(q, num, nn, d, dn);
        return;
    }
    W a[WordsUpTo + 4], b[WordsUpTo + 4], qq[WordsUpTo + 4] = {}, rr[WordsUpTo + 4] = {};   // cleared: the kernels' contract
    for (size_t i = 0; i < nn; i++) a[i] = num[nn - 1 - i];
    for (size_t i = 0; i < dn; i++) b[i] = d[dn - 1 - i];
    size_t qn = nn - dn + 1;
    FullIntCore::Div(CSpan(a, nn), CSpan(b, dn), Span(qq, qn), Span(rr, dn + 2));   // the remainder: right-aligned in dn + 2
    for (size_t i = 0; i < qn; i++) q[i] = qq[qn - 1 - i];
    for (size_t i = 0; i < dn; i++) num[i] = rr[dn + 1 - i];
}

// a: 2k words, the top word at least β/4. s: the root, k words; r: the remainder, k + 1 words
void SqrtRemW(W* s, W* r, const W* a, size_t k)
{
    if (k == 1)
    {
        W rh, rl;
        s[0] = Sqrt128(a[1], a[0], &rh, &rl);
        r[0] = rl;
        r[1] = rh;
        return;
    }
    size_t l = k / 2, h = k - l;
    W r1[WordsUpTo / 2 + 2];
    W* s1 = s + l;
    SqrtRemW(s1, r1, a + 2 * l, h);
    W num[WordsUpTo + 2];   // r1·β^l + a1: k + 1 words
    std::copy(a + l, a + 2 * l, num);
    std::copy(r1, r1 + h + 1, num + l);
    W dd[WordsUpTo / 2 + 2];   // 2·s1: h + 1 words
    W c = 0;
    for (size_t i = 0; i < h; i++)
    {
        dd[i] = (s1[i] << 1) | c;
        c = s1[i] >> 63;
    }
    dd[h] = c;
    size_t dn = c ? h + 1 : h;
    W q[WordsUpTo + 2];
    size_t qn = k + 1 - dn + 1;
    DivRemK(q, num, k + 1, dd, dn);   // num: u, dn words
    while (qn > 1 && q[qn - 1] == 0) qn--;
    // s = s1·β^l + q (q at most β^l: a carry into s1 at most)
    std::copy(q, q + std::min(qn, l), s);
    if (qn < l) std::fill(s + qn, s + l, W(0));
    W sTop = 0;
    for (size_t i = l; i < qn; i++) sTop += Add1(s + i, k - i, q[i]);
    // r = u·β^l + a0 - q²: k + 2 words, negative when s is one too big
    W rr[WordsUpTo + 3] = {};
    std::copy(a, a + l, rr);
    std::copy(num, num + dn, rr + l);
    W q2[WordsUpTo + 4];
    SqrK(q2, q, qn);
    W br = SubN(rr, rr, q2, 2 * qn);
    br = Sub1(rr + 2 * qn, k + 2 - 2 * qn, br);
    if (br || (rr[k + 1] >> 63))   // r < 0: r += 2s - 1, s -= 1
    {
        W t[WordsUpTo + 3];
        W cc = 0;
        for (size_t i = 0; i < k; i++)
        {
            t[i] = (s[i] << 1) | cc;
            cc = s[i] >> 63;
        }
        t[k] = (sTop << 1) | cc;
        t[k + 1] = 0;
        AddN(rr, rr, t, k + 2);
        Sub1(rr, k + 2, 1);
        sTop -= Sub1(s, k, 1);
    }
    std::copy(rr, rr + k + 1, r);
}

// a root of 2k <= 2·WordsUpTo words of n (most significant first, as FullInt), the top word at least β/4
FullInt RecWords(const FullInt& n, size_t k, FullInt& r)
{
    auto w = n.Words();
    W a[2 * WordsUpTo], s[WordsUpTo], rw[WordsUpTo + 1];
    for (size_t i = 0; i < 2 * k; i++) a[i] = w[2 * k - 1 - i];
    SqrtRemW(s, rw, a, k);
    r = FullInt::FromWords(std::span<const uint64_t>(rw, k + 1), WordOrder::LeastSignificantFirst);
    return FullInt::FromWords(std::span<const uint64_t>(s, k), WordOrder::LeastSignificantFirst);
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
    if (k <= WordsUpTo) return RecWords(n, k, r);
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
    size_t k = static_cast<size_t>(t / 128);
    if (k <= WordsUpTo)   // on words throughout: the shifts too
    {
        auto w = value.Words();
        size_t n = w.size(), ws = static_cast<size_t>(shift / 64);
        int bs = static_cast<int>(shift % 64);
        W a[2 * WordsUpTo] = {}, s[WordsUpTo], rw[WordsUpTo + 1];
        for (size_t i = 0; i < n; i++)   // a = value << shift, low word first
        {
            W x = w[n - 1 - i];
            a[i + ws] |= x << bs;
            if (bs && i + ws + 1 < 2 * k) a[i + ws + 1] |= x >> (64 - bs);
        }
        SqrtRemW(s, rw, a, k);
        int c = static_cast<int>(shift / 2);   // the root >> c: c < 64 (shift < 128)
        if (c)
            for (size_t i = 0; i < k; i++) s[i] = (s[i] >> c) | (i + 1 < k ? s[i + 1] << (64 - c) : 0);
        FullInt root = FullInt::FromWords(std::span<const uint64_t>(s, k), WordOrder::LeastSignificantFirst);
        if (remainder)
            *remainder = c ? value - root * root : FullInt::FromWords(std::span<const uint64_t>(rw, k + 1), WordOrder::LeastSignificantFirst);
        return root;
    }
    FullInt r, s = Rec(shift ? value << static_cast<int>(shift) : value, k, r);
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
