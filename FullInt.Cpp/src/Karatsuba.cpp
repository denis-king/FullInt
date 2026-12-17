// Port of FullInt.Core/Karatsuba.cs. Limbs are big-endian (index 0 = most significant
// word), so the low half of a number is its last m words: halves are plain subspans.
//
//   a = a1·B^m + a0,  b = b1·B^m + b0          (a0, b0: the low m words)
//   z0 = a0·b0,  z2 = a1·b1,  zm = |a1 - a0| · |b1 - b0|
//   a·b = z2·B^2m + (z0 + z2 ∓ zm)·B^m + z0    (∓: minus when (a1-a0) and (b1-b0) have the same sign)
#include <fullnumerics/Karatsuba.h>

#include <algorithm>
#include <bit>
#include <climits>
#include <cstdint>
#include <cstring>
#include <memory>
#include <stdexcept>
#include <vector>

namespace fullnumerics {

namespace {

// the C# version rents from ArrayPool per call; here one buffer per thread, grown on demand
// (the recursion of one Multiply uses it in nested slices, never two Multiply at once)
Span ThreadScratch(size_t words)
{
    thread_local std::unique_ptr<uint64_t[]> buffer;
    thread_local size_t capacity = 0;
    if (capacity < words)
    {
        buffer = std::make_unique_for_overwrite<uint64_t[]>(words);
        capacity = words;
    }
    return Span(buffer.get(), words);
}

#if FULLINT_ARM64 && FULLINT_ARM64_ASM
// Karatsuba levels down to the basecase (n x n words below Toom3Threshold): the kernels
// directly - no recursive Mul with its dispatch, |a1 - a0| and |b1 - b0| in one call (KaraDiff:
// the comparisons and the passes, an odd length without a padded copy), the middle of one pass
// (KaraMid); pieces below kara words go to the basecase. s: 8m words.
void KaraDirect(const uint64_t* a, const uint64_t* b, uint64_t* r, size_t n, uint64_t* s, size_t kara)
{
    if (n < kara)
    {
        Fullint64MultWIN(a, b, r, (int)n, (int)n, (int)(2 * n));
        return;
    }
    size_t m = (n + 1) / 2, h = n - m, len = 2 * n, hl = len - 3 * m;
    uint64_t *da = s, *db = s + m, *zm = s + 2 * m, *rest = s + 4 * m;
    KaraDirect(a + h, b + h, r + len - 2 * m, m, rest, kara);   // z0
    KaraDirect(a, b, r, h, rest, kara);                         // z2
    uint64_t codes = Fullint64KaraDiffWIN(a, b, da, db, (int64_t)m, (int64_t)h);   // |a1 - a0|, |b1 - b0| in one call
    auto sign = [](uint64_t c) { return c == 0 ? 0 : c == 1 ? 1 : -1; };
    int sa = sign(codes & 0xFF), sb = sign((codes >> 8) & 0xFF);
    if (sa != 0 && sb != 0) KaraDirect(da, db, zm, m, rest, kara);
    else std::memset(zm, 0, 2 * m * sizeof(uint64_t));
    uint64_t* p = r + len;
    uint64_t c = (sa == sb && sa != 0 ? Fullint64KaraMidSubWIN : Fullint64KaraMidAddWIN)(p, zm + 2 * m, (int64_t)m, (int64_t)hl);
    for (int k = 0; k < 2; k++)
    {
        int v = (int)((c >> (8 * k)) & 0xFF) - 1;
        for (size_t i = (2 + k) * m; i < len && v != 0; i++)
        {
            uint64_t& w = *(p - i - 1);
            if (v > 0) { uint64_t t = w + (uint64_t)v; v = t < w; w = t; }
            else { v = w == 0 ? -1 : 0; w--; }
        }
    }
}

// the same for a square: z0 = a0², z2 = a1², zm = (a1 - a0)² always subtracted; pieces below
// kara words to the square kernel. s: 8m words.
void SqrDirect(const uint64_t* a, uint64_t* r, size_t n, uint64_t* s, size_t kara)
{
    if (n < kara)
    {
        Fullint64SqrWIN(a, r, (int)n, (int)(2 * n));
        return;
    }
    size_t m = (n + 1) / 2, h = n - m, len = 2 * n, hl = len - 3 * m;
    uint64_t *da = s, *db = s + m, *zm = s + 2 * m, *rest = s + 4 * m;
    SqrDirect(a + h, r + len - 2 * m, m, rest, kara);   // z0
    SqrDirect(a, r, h, rest, kara);                     // z2
    uint64_t codes = Fullint64KaraDiffWIN(a, a, da, db, (int64_t)m, (int64_t)h);   // |a1 - a0| (twice: one call)
    uint64_t* p = r + len;
    uint64_t c;
    if ((codes & 0xFF) != 0)
    {
        SqrDirect(da, zm, m, rest, kara);
        c = Fullint64KaraMidSubWIN(p, zm + 2 * m, (int64_t)m, (int64_t)hl);
    }
    else
    {
        std::memset(zm, 0, 2 * m * sizeof(uint64_t));
        c = Fullint64KaraMidAddWIN(p, zm + 2 * m, (int64_t)m, (int64_t)hl);
    }
    for (int k = 0; k < 2; k++)
    {
        int v = (int)((c >> (8 * k)) & 0xFF) - 1;
        for (size_t i = (2 + k) * m; i < len && v != 0; i++)
        {
            uint64_t& w = *(p - i - 1);
            if (v > 0) { uint64_t t = w + (uint64_t)v; v = t < w; w = t; }
            else { v = w == 0 ? -1 : 0; w--; }
        }
    }
}
#endif

#if FULLINT_X64
// x64: Karatsuba levels down to the basecase (n x n words below Toom3Threshold) on the kernels
// directly, as KaraDirect on AArch64 - no recursive Mul with its dispatch; with BMI2 + ADX the
// middle in one pass (ToomLsh.asm's KaraMid), else the AddN passes of Mul. s: 8m words.
using MultKernel = void (*)(const uint64_t*, const uint64_t*, uint64_t*, int, int, int);

// d = |hi - lo| (m words), the sign of hi - lo; hi h words, lo m words (big-endian), h = m or
// m - 1. An odd n's halves (h = m - 1) went to the general Fullint64SubWIN: here lo's extra top
// word apart and the rest on the equal-length path (a level 20-110 core cycles less at 32-87 words)
FULLINT_FORCEINLINE int KaraDiff(const uint64_t* hi, const uint64_t* lo, uint64_t* d, size_t m, size_t h)
{
    if (h == m) return FullIntCore::Sub(CSpan(hi, h), CSpan(lo, m), Span(d, m));
    if (lo[0] != 0)   // lo > hi: lo - hi
    {
        d[0] = lo[0] - Fullint64SubNWIN(lo + 1, hi, d + 1, (int64_t)h);
        return -1;
    }
    d[0] = 0;
    return FullIntCore::Sub(CSpan(hi, h), CSpan(lo + 1, h), Span(d + 1, h));
}

void KaraDirectX(const uint64_t* a, const uint64_t* b, uint64_t* r, size_t n, uint64_t* s, size_t kara, MultKernel mult, bool fused)
{
    if (n < kara)
    {
        mult(a, b, r, (int)n, (int)n, (int)(2 * n));
        return;
    }
    size_t m = (n + 1) / 2, h = n - m, len = 2 * n, hl = len - 3 * m;
    uint64_t *da = s, *db = s + m, *zm = s + 2 * m, *rest = s + 4 * m;
    KaraDirectX(a + h, b + h, r + len - 2 * m, m, rest, kara, mult, fused);   // z0
    KaraDirectX(a, b, r, h, rest, kara, mult, fused);                         // z2
    int sa = KaraDiff(a, a + h, da, m, h);
    int sb = KaraDiff(b, b + h, db, m, h);
    uint64_t* p = r + len;
    if (fused)
    {
        if (sa != 0 && sb != 0) KaraDirectX(da, db, zm, m, rest, kara, mult, fused);
        else std::memset(zm, 0, 2 * m * sizeof(uint64_t));
        uint64_t c = (sa == sb && sa != 0 ? Fullint64KaraMidSubWIN_adx : Fullint64KaraMidAddWIN_adx)(p, zm + 2 * m, (int64_t)m, (int64_t)hl);
        for (int k = 0; k < 2; k++)
        {
            int v = (int)((c >> (8 * k)) & 0xFF) - 1;
            for (size_t i = (2 + k) * m; i < len && v != 0; i++)
            {
                uint64_t& w = *(p - i - 1);
                if (v > 0) { uint64_t t = w + (uint64_t)v; v = t < w; w = t; }
                else { v = w == 0 ? -1 : 0; w--; }
            }
        }
        return;
    }
    if (sa != 0 && sb != 0) KaraDirectX(da, db, zm, m, rest, kara, mult, fused);
    auto at = [&](size_t pos, size_t w) { return p - pos - w; };
    uint64_t cH = Fullint64AddNWIN(at(m, m), at(2 * m, m), at(2 * m, m), (int64_t)m);
    uint64_t c1 = Fullint64AddNWIN(at(0, m), at(2 * m, m), at(m, m), (int64_t)m);
    uint64_t c2 = 0;
    if (hl > 0)
    {
        c2 = Fullint64AddNWIN(at(2 * m, hl), at(3 * m, hl), at(2 * m, hl), (int64_t)hl);
        for (size_t i = hl; i < m && c2; i++) c2 = ++*(p - 2 * m - i - 1) == 0;
    }
    auto carry = [&](size_t pos, uint64_t c)
    {
        for (size_t i = pos; i < len && c; i++)
        {
            uint64_t& w = *(p - i - 1);
            uint64_t v = w + c;
            c = v < c;
            w = v;
        }
    };
    carry(2 * m, c1 + cH);
    carry(3 * m, c2 + cH);
    if (sa != 0 && sb != 0)
    {
        uint64_t* t = at(m, 2 * m);
        if (sa == sb)
        {
            uint64_t bw = Fullint64SubNWIN(t, zm, t, (int64_t)(2 * m));
            for (size_t i = 3 * m; i < len && bw; i++) bw = (*(p - i - 1))-- == 0;
        }
        else
            carry(3 * m, Fullint64AddNWIN(t, zm, t, (int64_t)(2 * m)));
    }
}

MultKernel KaraBase() noexcept
{
    return KernelChoice::MulAdx() ? Fullint64MultWIN_adx : [](const uint64_t* a, const uint64_t* b, uint64_t* r, int la, int lb, int lr)
    { Fullint64MultWIN(a, b, r, la, lb, lr); };
}
#endif

// r = a·b (N = m + k words, k < m) from c = a·b mod β^m - 1 (the cyclic NTT on m words, a
// transform it fills) and lo = a·b mod β^k (the low short product): with q = (r - c) / (β^m - 1),
// r = q·β^m + c - q, so q ≡ c - lo (mod β^k); r < β^N with max(a, b) above k words puts q below
// β^k, so q = (c - lo) mod β^k exactly.
void NttWrap(CSpan a, CSpan b, Span r, size_t m)
{
    size_t N = r.size(), k = N - m;
    Karatsuba::NttMultiplyCyclic(a, b, r.subspan(k, m));   // c in r's low m words
    std::vector<uint64_t> lo(k);
    Karatsuba::MultiplyLow(a, b, lo);
    Span q = r.subspan(0, k);                              // q in r's top k words: r = q·β^m + c
    if (FullIntCore::Sub(r.subspan(N - k, k), lo, q) < 0)  // c - lo < 0: q = β^k - |c - lo|
    {
        size_t i = k;
        while (i > 0 && q[i - 1] == 0) i--;
        if (i > 0)
        {
            q[i - 1] = 0 - q[i - 1];
            while (--i > 0) q[i - 1] = ~q[i - 1];
        }
    }
    // r -= q: q's words from r's low end, the borrow on into r (into q's own words at the top)
    std::copy(q.begin(), q.end(), lo.begin());
    uint64_t borrow = 0;
    for (size_t i = 0; i < N; i++)
    {
        if (i >= k && borrow == 0) break;
        uint64_t& w = r[N - 1 - i];
        uint64_t y = i < k ? lo[k - 1 - i] : 0, x = w;
        w = x - y - borrow;
        borrow = x < y || (x == y && borrow) ? 1 : 0;
    }
}

}  // namespace

void Karatsuba::Multiply(CSpan a, CSpan b, Span r)
{
    Multiply(a, b, r, SettingsSnapshot::Current());
}

void Karatsuba::Multiply(CSpan a, CSpan b, Span r, const SettingsSnapshot& cfg)
{
    if (r.size() != a.size() + b.size()) throw std::invalid_argument("r.size() must be a.size() + b.size()");
#if FULLINT_ARM64 && FULLINT_ARM64_ASM
    // equal lengths below Toom-3 (the products of the API from Threshold words): KaraDirect with
    // its scratch on the stack, not the dispatch's overloads, checks and thread scratch (N1:
    // ~15 ns a call, 2-4% at 14-22 words)
    size_t n = a.size();
    if (n == b.size() && n >= (size_t)cfg.Kara && n < (size_t)cfg.Toom3 && n <= 128 && r.size() == 2 * n && !Same(a, b))
    {
        uint64_t s[8 * 64 + 8];
        KaraDirect(a.data(), b.data(), r.data(), n, s, (size_t)cfg.Kara);
        return;
    }
    // a square likewise below its Toom-3 (SqrDirect)
    if (Same(a, b) && n >= (size_t)cfg.Sqr && n < (size_t)(cfg.SqrToom3 > 0 ? cfg.SqrToom3 : cfg.Toom3) && n <= 128)
    {
        uint64_t s[8 * 64 + 8];
        SqrDirect(a.data(), r.data(), n, s, (size_t)cfg.Sqr);
        return;
    }
#endif
#if FULLINT_X64
    // equal lengths up to 64 words below Toom-3: KaraDirectX with its scratch on the stack (under a
    // page: no stack probe), not the dispatch and the thread's scratch; longer ones through MulTop
    {
        size_t n = a.size();
        if (n == b.size() && n >= (size_t)cfg.Kara && n < (size_t)cfg.Toom3 && n <= 64 && !Same(a, b))
        {
            uint64_t s[8 * 32 + 8];
            KaraDirectX(a.data(), b.data(), r.data(), n, s, (size_t)cfg.Kara, KaraBase(), KernelChoice::MulAdx());
            return;
        }
    }
#endif
    MulTop(a, b, r, Limits{ cfg.Kara, cfg.Toom3, cfg.Toom4, cfg.Toom6, cfg.Fft, cfg.Sqr, cfg.Ntt, cfg.NttBalanced, cfg.Toom8,
                            cfg.SqrToom3, cfg.SqrToom4, cfg.SqrToom6, &cfg });
}

void Karatsuba::Multiply(CSpan a, CSpan b, Span r, int threshold, int toom3Threshold)
{
    Multiply(a, b, r, threshold, toom3Threshold, Toom4Threshold);
}

void Karatsuba::Multiply(CSpan a, CSpan b, Span r, int threshold, int toom3Threshold, int toom4Threshold)
{
    Multiply(a, b, r, threshold, toom3Threshold, toom4Threshold, FftThreshold);
}

void Karatsuba::Multiply(CSpan a, CSpan b, Span r, int threshold, int toom3Threshold, int toom4Threshold, int fftThreshold)
{
    Multiply(a, b, r, threshold, toom3Threshold, toom4Threshold, Toom6Threshold, fftThreshold);
}

void Karatsuba::Multiply(CSpan a, CSpan b, Span r, int threshold, int toom3Threshold, int toom4Threshold, int toom6Threshold, int fftThreshold)
{
    Multiply(a, b, r, threshold, toom3Threshold, toom4Threshold, toom6Threshold, Toom8Threshold, fftThreshold);
}

void Karatsuba::Multiply(CSpan a, CSpan b, Span r, int threshold, int toom3Threshold, int toom4Threshold, int toom6Threshold,
                         int toom8Threshold, int fftThreshold)
{
    if (fftThreshold < 8) throw std::out_of_range("fftThreshold");
    if (threshold < 2) throw std::out_of_range("threshold");
    if (toom3Threshold < 3) throw std::out_of_range("toom3Threshold");
    if (toom4Threshold < 4) throw std::out_of_range("toom4Threshold");
    if (toom6Threshold < 6) throw std::out_of_range("toom6Threshold");
    if (toom8Threshold < 8) throw std::out_of_range("toom8Threshold");
    if (r.size() != a.size() + b.size()) throw std::invalid_argument("r.size() must be a.size() + b.size()");

    // the NTT only with the default thresholds: explicit ones (tests, tuning) keep the levels they name
    const SettingsSnapshot& c = SettingsSnapshot::Current();
    bool defaults = threshold == c.Kara && toom3Threshold == c.Toom3 && toom4Threshold == c.Toom4
        && toom6Threshold == c.Toom6 && toom8Threshold == c.Toom8 && fftThreshold == c.Fft;
    MulTop(a, b, r, Limits{ threshold, toom3Threshold, toom4Threshold, toom6Threshold, fftThreshold, threshold == c.Kara ? c.Sqr : threshold,
                            defaults ? c.Ntt : INT_MAX, defaults ? c.NttBalanced : 0, toom8Threshold,
                            defaults ? c.SqrToom3 : 0, defaults ? c.SqrToom4 : 0, defaults ? c.SqrToom6 : 0, &c });
}

// the outermost Multiply: its scratch
void Karatsuba::MulTop(CSpan a, CSpan b, Span r, const Limits& lim)
{
    // the thread's scratch for the outermost call; a call from inside one (the NTT wrap's low
    // product through MultiplyLow) its own, the outer levels' words stay where they are
    thread_local int depth = 0;
    struct Depth { Depth() { depth++; } ~Depth() { depth--; } };
    size_t len = ScratchLength(a.size(), b.size());
    if (depth == 0)
    {
        Depth d;
        Mul(a, b, r, ThreadScratch(len), lim);
        return;
    }
    std::vector<uint64_t> own(len);
    Depth d;
    Mul(a, b, r, own, lim);
}

// r = a · b, r.size() == a.size() + b.size(). The scratch is dirty on entry: everything taken
// from it is fully written before it is read.
void Karatsuba::Mul(CSpan a, CSpan b, Span r, Span scratch, const Limits& lim)
{
    if (a.size() < b.size()) std::swap(a, b);
    size_t la = a.size(), lb = b.size();
    // a square (the same words twice, as the Toom and FFT levels pass their values of a square):
    // one evaluation, every subproduct a square again, the square kernel below
    bool square = Same(a, b);

    if (square ? lb < (size_t)lim.SqrKara : lb < (size_t)lim.Kara)
    {
        if (square) FullIntCore::Sqr(a, r);
        else FullIntCore::Mult(a, b, r);   // basecase: the column multiply
        return;
    }

    size_t m = (la + 1) / 2;
#if FULLINT_ARM64 && FULLINT_ARM64_ASM
    if (la == lb && !square && la < (size_t)lim.Toom3)
    {
        KaraDirect(a.data(), b.data(), r.data(), la, scratch.data(), (size_t)lim.Kara);
        return;
    }
    if (square && la < (size_t)(lim.SqrToom3 > 0 ? lim.SqrToom3 : lim.Toom3))
    {
        SqrDirect(a.data(), r.data(), la, scratch.data(), (size_t)lim.SqrKara);
        return;
    }
#endif
#if FULLINT_X64
    if (la == lb && !square && la < (size_t)lim.Toom3)
    {
        KaraDirectX(a.data(), b.data(), r.data(), la, scratch.data(), (size_t)lim.Kara, KaraBase(), KernelChoice::MulAdx());
        return;
    }
#endif
    if (lb <= m)
    {
        MulUnbalanced(a, b, r, scratch, lim);
        return;
    }

    // the NTT: from half of its threshold when the product fills its transform, from the threshold
    // always; balanced products on a narrow ARM64 core (NttBalancedFrom): from the threshold on a
    // power-of-two transform filled to 5/6, from NttBalancedFrom always
    // (squares on their own thresholds: SqrNttFrom, SqrNttBalancedFrom)
    bool nttBalanced = lim.NttBalanced > 0 && 4 * la <= 5 * lb;
    const SettingsSnapshot& cfg = lim.Settings();
    if (nttBalanced && cfg.NttWrap > 0 && la + lb > (size_t)cfg.NttWrap)
    {
        // above a power of two m by at most a quarter (the plain transform 3·2^a, 1.5 times
        // the cyclic one): the cyclic product on m and the low k = N - m words (NttWrap);
        // from m = 32768 words by 3/16 (the low product grows faster than the transform)
        size_t n = la + lb, mw = std::bit_floor(n - 1);
        // (with the truncated transform, NttTft, squares too: below m = 8192 to 19/16, from it
        // below 9/8 - above them the TFT wins. N1 with the Chinese remainder in passes, against
        // GMP, wrap / TFT, squares: m 4096, N = 1.16·m 0.83 / 0.91, 1.25 0.86 / 0.81; m 8192, 1.11
        // 0.99 / 1.04, 1.125 1.03 / 1.02, 1.19 1.12 / 1.10, 1.25 1.19 / 1.01; products alike, closer)
        bool within = cfg.NttTft > 0 ? (mw < 8192 ? 16 * n <= 19 * mw : 8 * n < 9 * mw)
                                 : mw < 32768 ? 4 * n <= 5 * mw : 16 * n <= 19 * mw;
        if (mw >= (size_t)cfg.NttWrap && within && NttFits(mw))
        {
            NttWrap(a, b, r, mw);
            return;
        }
    }
    bool sqrRule = square && nttBalanced && cfg.SqrNtt > 0;
    size_t nttFrom = sqrRule ? (size_t)cfg.SqrNtt : (size_t)lim.Ntt, nttAlways = sqrRule ? (size_t)cfg.SqrNttBalanced : (size_t)lim.NttBalanced;
    // (the truncated transform below nttAlways: products from NttTftWorthFrom, squares from SqrNttTftFrom)
    size_t tftFrom = sqrRule ? (cfg.SqrNttTft > 0 ? (size_t)cfg.SqrNttTft : SIZE_MAX) : (size_t)cfg.NttTftWorth;
    if (nttBalanced ? lb >= nttFrom && (lb >= nttAlways ? NttFits(la + lb) : NttWorthBalanced(la + lb, lb >= tftFrom))
                    : lb >= (size_t)lim.Ntt / 2 && NttWorth(la + lb, lb >= (size_t)lim.Ntt))
    {
        NttMultiply(a, b, r);
        return;
    }

    if (lb >= (size_t)lim.Fft)
    {
        FftMul(a, b, r, lim, 0);
        return;
    }

    if (lb >= (size_t)lim.Toom8 && lb > 7 * ((la + 7) / 8) && la >= 64)   // b reaches its top eighth
    {
        Toom8(a, b, r, scratch, lim);
        return;
    }

    size_t toom6 = square && lim.SqrToom6 > 0 ? (size_t)lim.SqrToom6 : (size_t)lim.Toom6;   // (squares' own)
    if (lb >= toom6 && lb > 5 * ((la + 5) / 6) && la >= 36)   // b reaches its top sixth
    {
        Toom6(a, b, r, scratch, lim);
        return;
    }

    // squares on their own Toom-4 / Toom-3 thresholds (SqrToom4Threshold, SqrToom3Threshold)
    size_t toom4 = square && lim.SqrToom4 > 0 ? (size_t)lim.SqrToom4 : (size_t)lim.Toom4;
    size_t toom3 = square && lim.SqrToom3 > 0 ? (size_t)lim.SqrToom3 : (size_t)lim.Toom3;
    if (lb >= toom4 && lb > 3 * ((la + 3) / 4))   // b reaches its top quarter
    {
        Toom4(a, b, r, scratch, lim);
        return;
    }

    if (la >= (size_t)lim.Toom4 && la > 3 * ((la + 3) / 4) && lb > 2 * ((la + 3) / 4) && lb <= 3 * ((la + 3) / 4))   // b above half of a, not to its top quarter (a3 not empty)
    {
        Toom43(a, b, r, scratch, lim);
        return;
    }

    if (lb >= toom3 && lb > 2 * ((la + 2) / 3))   // b reaches its top third
    {
        Toom3(a, b, r, scratch, lim);
        return;
    }

    size_t len = la + lb;
    CSpan a1 = a.subspan(0, la - m), a0 = a.subspan(la - m);
    CSpan b1 = b.subspan(0, lb - m), b0 = b.subspan(lb - m);

    // z0 and z2 go straight into their final places in r (they do not overlap)
    Span z0 = r.subspan(len - 2 * m);        // 2m words
    Span z2 = r.subspan(0, len - 2 * m);     // (la - m) + (lb - m) words

    Span da = scratch.subspan(0, m);
    Span db = square ? da : scratch.subspan(m, m);
    Span zm = scratch.subspan(2 * m, 2 * m);
    Span rest = scratch.subspan(6 * m + 1);  // for the recursive calls, one at a time (4m on: free)

    Mul(a0, b0, z0, rest, lim);
    Mul(a1, b1, z2, rest, lim);

    int sa = FullIntCore::Sub(a1, a0, da);   // da = |a1 - a0|, sa = sign of (a1 - a0)
    int sb = square ? sa : FullIntCore::Sub(b1, b0, db);   // a square: (a1 - a0)², subtracted
    if (sa != 0 && sb != 0) Mul(da, db, zm, rest, lim);

    // r += (z0 + z2 ∓ zm)·B^m in place, z0 and z2 in their halves of r (positions from the low
    // end: z0 at [0, 2m), z2 at [2m, len)). Halves of m words: z0 = (z0h, z0l), z2 = (z2h, z2l),
    // z2h the rest (len - 3m <= m words). The words [m, 2m) become z0h + z0l + z2l and [2m, 3m)
    // z2l + z0h + z2h: both hold H = z0h + z2l, so it is added once (5m words of passes, not 6m).
    // Neoverse-N1: 128 words 0.96, 16-64 0.98. C# keeps the middle in a buffer (z0 + z2, ∓ zm,
    // added in): there each kernel call costs an interop transition, and this takes one more
    // (N1: 1-3% slower at 16-256 words).
    size_t hl = len - 3 * m;                                       // z2h's words
    uint64_t* p = r.data() + len;                                  // past the lowest word
#if FULLINT_ARM64 && FULLINT_ARM64_ASM
    // AArch64: the whole middle with ∓ zm in one pass (ToomLsh.s), the two carries it leaves
    // (-1..3) added here (Neoverse-N1: a call and its passes over m words ~10 cycles each)
    if (sa != 0 && sb != 0)
    {
        uint64_t c = (sa == sb ? Fullint64KaraMidSubWIN : Fullint64KaraMidAddWIN)(p, zm.data() + 2 * m, (int64_t)m, (int64_t)hl);
        auto ripple = [&](size_t pos, int v)
        {
            for (size_t i = pos; i < len && v != 0; i++)
            {
                uint64_t& w = *(p - i - 1);
                if (v > 0) { uint64_t s = w + (uint64_t)v; v = s < w; w = s; }
                else { v = w == 0 ? -1 : 0; w--; }
            }
        };
        ripple(2 * m, (int)(c & 0xFF) - 1);
        ripple(3 * m, (int)((c >> 8) & 0xFF) - 1);
        return;
    }
#endif
    auto at = [&](size_t pos, size_t w) { return p - pos - w; };   // the words [pos, pos + w)
    uint64_t cH = Fullint64AddNWIN(at(m, m), at(2 * m, m), at(2 * m, m), (int64_t)m);   // H into z2l's place
    uint64_t c1 = Fullint64AddNWIN(at(0, m), at(2 * m, m), at(m, m), (int64_t)m);       // [m, 2m) = z0l + H
    uint64_t c2 = 0;
    if (hl > 0)                                                    // [2m, 3m) = H + z2h
    {
        c2 = Fullint64AddNWIN(at(2 * m, hl), at(3 * m, hl), at(2 * m, hl), (int64_t)hl);
        for (size_t i = hl; i < m && c2; i++) c2 = ++*(p - 2 * m - i - 1) == 0;
    }
    // the carries: of the low half (and H's in it) at 2m, of the high half (and H's) at 3m
    auto carry = [&](size_t pos, uint64_t c)
    {
        for (size_t i = pos; i < len && c; i++)
        {
            uint64_t& w = *(p - i - 1);
            uint64_t v = w + c;
            c = v < c;
            w = v;
        }
    };
    carry(2 * m, c1 + cH);
    carry(3 * m, c2 + cH);
    if (sa != 0 && sb != 0)   // ∓ zm (2m words) at m: (a1 - a0)(b1 - b0) subtracted
    {
        uint64_t* t = at(m, 2 * m);
        if (sa == sb)
        {
            uint64_t b = Fullint64SubNWIN(t, zm.data(), t, (int64_t)(2 * m));
            for (size_t i = 3 * m; i < len && b; i++) b = (*(p - i - 1))-- == 0;
        }
        else
            carry(3 * m, Fullint64AddNWIN(t, zm.data(), t, (int64_t)(2 * m)));
    }
}

// r[0 .. upTo) += c (the value fits there). Only the words c lands on and one for its carry: the
// Add kernel walks its whole first operand (it copies it on), so an add into all of r above
// c's place (as before) cost the length of the product per coefficient - 9 of them per Toom-6
// level, ~63k words of passes instead of ~18k. A carry beyond them goes on by hand (rare).
void Karatsuba::AddAt(Span r, CSpan c, size_t upTo)
{
    size_t z = 0;
    while (z + 1 < c.size() && c[z] == 0) z++;
    CSpan v = c.subspan(z);
    size_t width = std::min(upTo, v.size() + 1);
    Span target = r.subspan(upTo - width, width);
    if (FullIntCore::Add(target, v, target) != 0)
        for (size_t j = upTo - width; j-- > 0;)
            if (++r[j] != 0) break;
}

// a much longer than b (b.size() <= half of a): a is cut into chunks of b.size() words from
// the low end, each chunk·b (balanced, so Karatsuba again) is added in at its place.
void Karatsuba::MulUnbalanced(CSpan a, CSpan b, Span r, Span scratch, const Limits& lim)
{
    size_t la = a.size(), lb = b.size(), len = la + lb;
    std::memset(r.data(), 0, r.size_bytes());

    Span tmp = scratch.subspan(0, 2 * lb);
    Span rest = scratch.subspan(2 * lb);

    for (size_t done = 0; done < la; done += lb)    // done = low words of a already multiplied
    {
        size_t c = std::min(lb, la - done);
        CSpan chunk = a.subspan(la - done - c, c);
        Span t = tmp.subspan(0, c + lb);
        Mul(chunk, b, t, rest, lim);

        // only the c + lb words at this offset change: everything below fits there, no carry out
        Span target = r.subspan(len - done - c - lb, c + lb);
        FullIntCore::Add(target, t, target);
    }
}

}  // namespace fullnumerics
