// Short products: the low half of a product (Mulders' recursion over the full multiply).
//
//   low_n(a·b) = low_n(a0·b0) + β^k·( low_l(a1·b0) + low_l(a0·b1) ),  l = n - k
//   a0, b0: the low k words, a1, b1: the next l words (the words above n do not matter).
//   k = 0.7n: one full product of k words and two short ones of l words - about 0.8 of the
//   full n x n product over Karatsuba / Toom (0.7^1.58 + 2·0.3^1.58·0.8), about 0.55 at the
//   basecase sizes (the MulLoAdx.asm kernel: the triangle of the column multiply).
#include <fullnumerics/Karatsuba.h>

#include <algorithm>
#include <bit>
#include <cstring>
#include <vector>

namespace fullnumerics {

namespace {

// the low w words of x (all of x if shorter)
CSpan Low(CSpan x, size_t w) { return x.size() <= w ? x : x.subspan(x.size() - w); }

// words [k, k + l) from the low end of x, as a span (empty if x is shorter than k)
CSpan Mid(CSpan x, size_t k, size_t l)
{
    if (x.size() <= k) return CSpan();
    size_t top = std::min(x.size(), k + l);
    return x.subspan(x.size() - top, top - k);
}

}  // namespace

void Karatsuba::MultiplyLow(CSpan a, CSpan b, Span r)
{
    size_t n = r.size();
    a = Low(a, n);
    b = Low(b, n);
    if (a.empty() || b.empty()) { std::memset(r.data(), 0, r.size_bytes()); return; }
    size_t la = a.size(), lb = b.size();
    if (std::min(la, lb) < (size_t)MulLoThreshold || n < 8)
    {
#if FULLINT_X86_FAMILY
        if (Cpu::Has(Cpu::Bmi2 | Cpu::Adx) && n <= la + lb)   // MulLoAdx.asm (x86: in 32-bit digits)
        {
            Fullint64MulLoWIN_adx(a.data(), b.data(), r.data(), (int)la, (int)lb, (int)n);
            return;
        }
#elif FULLINT_ARM64 || FULLINT_ARM32
        if (n <= la + lb)   // AArch64 Sqr.s; ARMv7 (portable C++ or arm32 asm)
        {
            Fullint64MulLoWIN(a.data(), b.data(), r.data(), (int)la, (int)lb, (int)n);
            return;
        }
#endif
        std::vector<uint64_t> full(la + lb);
        Multiply(a, b, full);
        std::memset(r.data(), 0, r.size_bytes());
        size_t w = std::min(n, la + lb);
        std::copy(full.end() - w, full.end(), r.end() - w);
        return;
    }

    size_t k = (n * 7 + 9) / 10, l = n - k;
    // low_n(a0·b0): a0, b0 the low k words (2k >= n words of product)
    CSpan a0 = Low(a, k), b0 = Low(b, k);
    std::vector<uint64_t> full(a0.size() + b0.size());
    Multiply(a0, b0, full);
    std::memset(r.data(), 0, r.size_bytes());
    size_t w = std::min(n, full.size());
    std::copy(full.end() - w, full.end(), r.end() - w);
    if (l == 0) return;
    // + β^k·(low_l(a1·b0) + low_l(a0·b1)) mod β^n: into r's top l words
    std::vector<uint64_t> t(l);
    Span top = r.subspan(0, l);
    CSpan a1 = Mid(a, k, l), b1 = Mid(b, k, l);
    if (a.data() == b.data() && la == lb)   // a square: the two terms are one, twice
    {
        if (a1.empty()) return;
        MultiplyLow(a1, Low(a, l), t);
        FullIntCore::Add(top, t, top);
        FullIntCore::Add(top, t, top);
        return;
    }
    if (!a1.empty())
    {
        MultiplyLow(a1, Low(b, l), t);
        FullIntCore::Add(top, t, top);              // a carry out of the top: dropped (mod β^n)
    }
    if (!b1.empty())
    {
        MultiplyLow(Low(a, l), b1, t);
        FullIntCore::Add(top, t, top);
    }
}

// The high half, the mirror image (a = A1·β^l + A0, b = B1·β^l + B0, A1 and B1 the top k words):
//   ⌊a·b / β^n⌋ ≈ ⌊A1·B1 / β^(k-l)⌋ + high_l(A1'·B0) + high_l(A0·B1'),  l = n - k <= n / 2
//   A1', B1': the top l words of A1 and B1 (what drops below them times the other l words is
//   below β^n); A0·B0 below β^(2l) <= β^n. Each level drops under 6 units of β^n: the error
//   E(n) <= 6 + 2·E(l), E = 0 for the full product below MulHiThreshold words.
// the high half of n x n words by the full product: below MulHiThreshold, and from MulHiFullFrom
// where the full product sits on a cheap NTT - the wrap (2n at most a quarter above a power of
// two) or a power-of-two transform filled to 4/5 (the short product's pieces land on worse ones)
bool Karatsuba::MulHiFull(size_t n)
{
    if (n < (size_t)MulHiThreshold || n < 8) return true;
    if (MulHiFullFrom <= 0 || n < (size_t)MulHiFullFrom) return false;
    size_t N = 2 * n, c = NttCyclicLength(N);
    if (c == 0) return false;
    size_t p = std::bit_floor(N - 1);
    if (NttWrapFrom > 0 && p >= (size_t)NttWrapFrom && 4 * N <= 5 * p) return true;
    return (c & (c - 1)) == 0 && 5 * N >= 4 * c;
}

void Karatsuba::MultiplyHigh(CSpan a, CSpan b, Span r)
{
    size_t n = r.size();
    if (MulHiFull(n))
    {
        std::vector<uint64_t> full(2 * n);
        Multiply(a, b, full);
        std::copy(full.begin(), full.begin() + n, r.begin());
        return;
    }
    size_t l = std::min(n * (size_t)MulHiPercent / 100, n / 2), k = n - l;
    std::vector<uint64_t> full(2 * k);
    Multiply(a.subspan(0, k), b.subspan(0, k), full);
    std::copy(full.begin(), full.begin() + n, r.begin());           // ⌊A1·B1 / β^(k-l)⌋
    if (l == 0) return;
    std::vector<uint64_t> t(l);
    // r stays below the true ⌊a·b / β^n⌋ < β^n: no carry out of the sums
    MultiplyHigh(a.subspan(0, l), b.subspan(k, l), t);
    FullIntCore::Add(r, t, r);
    MultiplyHigh(a.subspan(k, l), b.subspan(0, l), t);
    FullIntCore::Add(r, t, r);
}

uint64_t Karatsuba::MulHiError(size_t n)
{
    if (MulHiFull(n)) return 0;
    size_t l = std::min(n * (size_t)MulHiPercent / 100, n / 2);
    return l == 0 ? 1 : 6 + 2 * MulHiError(l);
}

}  // namespace fullnumerics
