// Port of FullInt.Core/NewtonDivision.cs.
//
//   B' = B << sigma (n words, top bit set), A' = A << sigma.
//   Reciprocal of the top s words D of B': I ~ β^(2s)/D, s + 1 words (in (β^s, 2β^s]):
//     s small: one division;  otherwise h = s/2 + 1 (a guard word, so the error stays a few
//     units), Ih ~ β^(2h)/D_h (D_h: the top h words of D, recursively),
//     e = β^(s+h) - D·Ih (signed, small),  I = Ih·β^(s-h) + Ih·e/β^(2h).
//   Quotient blocks of t <= s words from the top: X = [R, next t words of A'] < B'·β^t,
//     q̂ = (top t words of X)·(top t + 1 words of I) / β^t  (a few units off the true q),
//     R = X - q̂·B', then q̂ -= 1 while that is negative, q̂ += 1 while R >= B'.
#include <fullnumerics/NewtonDivision.h>
#include <fullnumerics/FullHelper.h>
#include <fullnumerics/Karatsuba.h>

#include <algorithm>
#include <cstring>
#include <stdexcept>
#include <vector>

namespace fullnumerics {

namespace {

using Words = std::vector<uint64_t>;

CSpan DeleteZeros(CSpan v)
{
    size_t z = 0;
    while (z + 1 < v.size() && v[z] == 0) z++;
    return v.subspan(z);
}

int CompareEqualLength(CSpan x, CSpan y)
{
    for (size_t i = 0; i < x.size(); i++)
        if (x[i] != y[i]) return x[i] > y[i] ? 1 : -1;
    return 0;
}

bool IsZero(CSpan x)
{
    for (uint64_t w : x)
        if (w != 0) return false;
    return true;
}

void Increment(Span x)
{
    for (size_t i = x.size(); i-- > 0;)
        if (++x[i] != 0) return;
}

void Decrement(Span x)
{
    for (size_t i = x.size(); i-- > 0;)
        if (x[i]-- != 0) return;
}

// x = β^len - x (two's complement in place)
void NegateLow(Span x)
{
    for (auto& w : x) w = ~w;
    Increment(x);
}

// x = |x - y| for the value v = x - y mod β^m (x, y: m-word low parts) with |v| < β^m / 2;
// returns v < 0. x - y is v or v ± β^m: above β^m / 2 in size it is the latter, and β^m - |x - y|
// is its two's complement.
bool SignedLow(Span x, CSpan y)
{
    bool negative = FullIntCore::Sub(x, y, x) < 0;
    if ((x[0] >> 63) != 0)
    {
        for (auto& w : x) w = ~w;
        Increment(x);
        negative = !negative;
    }
    return negative && !IsZero(x);
}

// The words of the residue v = X - P taken modulo β^m - 1 and, apart, modulo β^k (k = CrtWords)
// - coprime, so the two give X - P exactly when |X - P| < β^(m+k) / 2: the cyclic product then
// needs m words for the value's own length, not two or three more (on the transform sizes,
// 2^a and 3·2^a, a power-of-two length went to the next size: half as long again).
constexpr size_t CrtWords = 3;

// the low CrtWords words of a·b (a shorter operand: zero words above it)
void LowProduct(CSpan a, CSpan b, Span r)
{
    uint64_t x[CrtWords] = {}, y[CrtWords] = {}, prod[2 * CrtWords];
    size_t ka = std::min(a.size(), CrtWords), kb = std::min(b.size(), CrtWords);
    std::copy(a.end() - ka, a.end(), x + CrtWords - ka);
    std::copy(b.end() - kb, b.end(), y + CrtWords - kb);
    FullIntCore::Mult(CSpan(x, CrtWords), CSpan(y, CrtWords), Span(prod, 2 * CrtWords));
    std::copy(prod + CrtWords, prod + 2 * CrtWords, r.begin());
}

// x - y modulo β^len, in place (two's complement words)
void SubLow(Span x, CSpan y)
{
    uint64_t borrow = 0;
    for (size_t i = x.size(); i-- > 0;)
    {
        uint64_t a = x[i], b = y[i];
        uint64_t d = a - b;
        uint64_t b1 = a < b ? 1 : 0;
        x[i] = d - borrow;
        borrow = b1 | (d < borrow ? 1 : 0);
    }
}

// v = X - P from xm, pm (X, P modulo β^m - 1, m words) and xl, pl (X, P modulo β^k, their low k
// words; k = CrtWords, or more with a cyclic length below n), |X - P| < β^(m+k) / 2: |v| in v (m + k words); returns X - P < 0.
// v1 = (X - P) mod β^m - 1, then X - P = v1 + j·(β^m - 1) with j = v1 - (X - P) modulo β^k;
// j above β^k / 2: the value below zero (v1 + j·(β^m - 1) - β^k·(β^m - 1)).
bool CrtResidue(CSpan xm, CSpan pm, CSpan xl, CSpan pl, Span v)
{
    size_t m = xm.size(), k = xl.size();   // k <= m
    Span v1 = v.subspan(k, m);
    // |x - p| and its sign; below zero: + β^m - 1, the complement of the words (x - p is never
    // -(β^m - 1): both residues below β^m - 1)
    if (FullIntCore::Sub(xm, pm, v1) < 0)
        for (auto& w : v1) w = ~w;
    std::vector<uint64_t> wv(xl.begin(), xl.end()), jv(v1.end() - k, v1.end());
    uint64_t *w = wv.data(), *j = jv.data();
    SubLow(Span(w, k), pl);                                          // (X - P) mod β^k
    SubLow(Span(j, k), CSpan(w, k));                                 // j
    std::copy(j, j + k, v.begin());                                  // v = j·β^m + v1 - j
    uint64_t c = 0;
    for (size_t i = 0; i < m + k; i++)
    {
        size_t at = m + k - 1 - i;
        uint64_t a = v[at], b = i < k ? j[k - 1 - i] : 0;
        uint64_t d = a - b;
        uint64_t b1 = a < b ? 1 : 0;
        v[at] = d - c;
        c = b1 | (d < c ? 1 : 0);
        if (i >= k && c == 0) break;
    }
    if ((j[0] >> 63) == 0) return false;
    NegateLow(v);                                                    // β^(m+k) - v
    Decrement(v.subspan(0, m));                                      // - β^k
    return !IsZero(v);
}

// r = R >> sigma: n words, right-aligned in r
void Finish(CSpan rem, int sigma, Span r)
{
    std::memset(r.data(), 0, r.size_bytes());
    FullIntCore::ShiftRight(rem, sigma, r.subspan(r.size() - rem.size()));
}

}  // namespace

void NewtonDivision::DivRem(CSpan a, CSpan b, Span q, Span r)
{
    DivRem(a, b, q, r, SettingsSnapshot::Current());
}

void NewtonDivision::DivRem(CSpan a, CSpan b, Span q, Span r, const SettingsSnapshot& cfg)
{
    DivRem(a, b, q, r, cfg.Split, cfg.InverseBase, (size_t)cfg.Cyclic, cfg);
}

void NewtonDivision::DivRem(CSpan a, CSpan b, Span q, Span r, int split, int inverseBase)
{
    DivRem(a, b, q, r, split, inverseBase, 0);
}

void NewtonDivision::DivRem(CSpan a, CSpan b, Span q, Span r, int split, int inverseBase, size_t cyclicFrom)
{
    DivRem(a, b, q, r, split, inverseBase, cyclicFrom, SettingsSnapshot::Current());
}

void NewtonDivision::DivRem(CSpan a, CSpan b, Span q, Span r, int split, int inverseBase, size_t cyclicFrom, const SettingsSnapshot& cfg)
{
    if (cyclicFrom == 0) cyclicFrom = (size_t)cfg.Cyclic;
    if (split < 0) throw std::out_of_range("split");
    if (inverseBase < 2) throw std::out_of_range("inverseBase");
    size_t n = b.size();
    int sigma = FullHelper::LeadingZeroCount(b[0]);

    // B' = B << sigma: n words, top bit set
    Words bShifted(n + 1);
    FullIntCore::ShiftLeft(b, sigma, bShifted);
    Run(a, CSpan(bShifted).subspan(1), sigma, nullptr, split, inverseBase, cyclicFrom, q, r, cfg);
}

NewtonDivision::Prepared NewtonDivision::Prepare(CSpan b)
{
    return Prepare(b, SettingsSnapshot::Current());
}

NewtonDivision::Prepared NewtonDivision::Prepare(CSpan b, const SettingsSnapshot& cfg)
{
    Prepared p;
    size_t n = b.size();
    p.sigma = FullHelper::LeadingZeroCount(b[0]);
    p.shifted.assign(n + 1, 0);
    FullIntCore::ShiftLeft(b, p.sigma, p.shifted);
    p.inverse = Inverse(CSpan(p.shifted).subspan(1), cfg.InverseBase, (size_t)cfg.Cyclic, cfg);   // n + 1 words
    if (n >= (size_t)cfg.Ntt / 2 && Karatsuba::NttWorth(2 * n, n >= (size_t)cfg.Ntt))
    {
        p.inverseImage = Karatsuba::NttPrepare(CSpan(p.inverse).subspan(1), 2 * n, false);
        if (size_t m = Karatsuba::NttCyclicLength(n)) p.divisorImage = Karatsuba::NttPrepare(CSpan(p.shifted).subspan(1), m, true);
    }
    return p;
}

void NewtonDivision::DivRem(CSpan a, const Prepared& p, Span q, Span r)
{
    DivRem(a, p, q, r, SettingsSnapshot::Current());
}

void NewtonDivision::DivRem(CSpan a, const Prepared& p, Span q, Span r, const SettingsSnapshot& cfg)
{
    Run(a, CSpan(p.shifted).subspan(1), p.sigma, &p.inverse, 1, cfg.InverseBase, (size_t)cfg.Cyclic, q, r, cfg, false, &p);
}

// the division by B' = B << sigma (n words, top bit set); inverseN: B''s whole reciprocal (n + 1
// words, the blocks then take n words, any shorter ones truncate it), or none: one of the
// length the split asks for, computed here
void NewtonDivision::Quotient(CSpan a, CSpan b, Span q)
{
    Quotient(a, b, q, SettingsSnapshot::Current());
}

void NewtonDivision::Quotient(CSpan a, CSpan b, Span q, const SettingsSnapshot& cfg)
{
    size_t n = b.size();
    int sigma = FullHelper::LeadingZeroCount(b[0]);
    Words bShifted(n + 1);
    FullIntCore::ShiftLeft(b, sigma, bShifted);
    Words r(n + 2);
    if (Run(a, CSpan(bShifted).subspan(1), sigma, nullptr, cfg.Split, cfg.InverseBase, (size_t)cfg.Cyclic, q, r, cfg, true)) return;
    Run(a, CSpan(bShifted).subspan(1), sigma, nullptr, cfg.Split, cfg.InverseBase, (size_t)cfg.Cyclic, q, r, cfg);
}

bool NewtonDivision::Run(CSpan a, CSpan bn, int sigma, const std::vector<uint64_t>* inverseN, int split, int inverseBase,
                         size_t cyclicFrom, Span q, Span r, const SettingsSnapshot& cfg, bool quotientOnly, const Prepared* prepared)
{
    size_t la = a.size(), n = bn.size();
    // quotientOnly: A'·β, the quotient one guard word longer
    Words aShifted(la + 1 + (quotientOnly ? 1 : 0));
    FullIntCore::ShiftLeft(a, sigma, Span(aShifted).subspan(0, la + 1));
    CSpan at = DeleteZeros(aShifted);

    std::memset(q.data(), 0, q.size_bytes());
    Words rem(n);
    if (at.size() < n || (at.size() == n && CompareEqualLength(at, bn) < 0))
    {
        std::copy(at.begin(), at.end(), rem.end() - at.size());     // A' < B': q = 0
        if (!quotientOnly) Finish(rem, sigma, r);
        return true;
    }

    size_t qn = at.size() - n;                                       // quotient words below the top one
    Words quotient(qn + 1);
    std::copy(at.begin(), at.begin() + n, rem.begin());
    if (CompareEqualLength(rem, bn) >= 0)
    {
        FullIntCore::Sub(rem, bn, rem);
        quotient[0] = 1;
    }

    if (qn > 0)
    {
        size_t s;
        Words own;
        const Words* inv;
        if (inverseN)
        {
            s = n;
            inv = inverseN;
        }
        else
        {
            if (split == 0) split = qn >= 2 * n ? cfg.LongSplit : n < (size_t)cfg.SplitFrom ? 1 : Split3(n, cfg) ? 3 : 2;
            // blocks of n / split words (k divisor lengths of quotient: of qn / (k·split) if
            // shorter): a quotient a word or two over (the shift of A, the guard word) goes into a
            // short first block, the others keep the even length
            size_t k = std::max<size_t>(1, qn / n);
            s = std::max<size_t>(1, std::min(n / (size_t)split, qn / (k * (size_t)split)));
            own = Inverse(bn.subspan(0, s), inverseBase, cyclicFrom, cfg);   // s + 1 words
            inv = &own;
        }

        size_t t = qn - (qn - 1) / s * s;                            // the first block: 1..s words
        Words x(n + s), prod(2 * s + 1), tb(n + s), hiA(s + 1), hiB(s + 1), hiR(s + 1);
        // long: T = q̂·B' only modulo β^m - 1 (m >= n, the cyclic NTT / FFT, about half the
        // product) and its low CrtWords words: R = X - T is below 8·B' < β^(m+k) / 2 in size, so
        // the two residues give it back (CrtResidue)
        // (a prepared divisor with its transform: always the cyclic product, with that transform)
        const Karatsuba::NttImage* bImage = prepared && prepared->divisorImage.L ? &prepared->divisorImage : nullptr;
        const Karatsuba::NttImage* iImage = prepared && prepared->inverseImage.L ? &prepared->inverseImage : nullptr;
        bool wrap = bImage || n >= cyclicFrom;
        size_t mw = bImage ? bImage->words : wrap ? Karatsuba::MulModLength(n, cyclicFrom) : 0;
        // a cyclic length below n (WrapLowPercent): the low kw = n - m + CrtWords words apart,
        // B' folded modulo β^m - 1 once (the transform takes no longer operand)
        size_t kw = CrtWords;
        Words bf;
        if (wrap && !bImage && cfg.WrapLow > 0 && mw > n && 8 * n < 7 * mw)
        {
            size_t mc = Karatsuba::NttCyclicLength(n / 2 + 1);
            while (mc > 0)
            {
                size_t next = Karatsuba::NttCyclicLength(mc + 1);
                if (next == 0 || next >= n) break;
                mc = next;
            }
            if (mc > 0 && mc < n && 100 * (n - mc + CrtWords) <= (size_t)cfg.WrapLow * n && n - mc + CrtWords <= mc && s <= mc)
            {
                mw = mc;
                kw = n - mc + CrtWords;
                bf.resize(mw);
                Karatsuba::FoldMod(bn, bf);
            }
        }
        CSpan bm = bf.empty() ? bn : CSpan(bf);
        Words xm(mw), tm(mw), xv(wrap ? mw + kw : 0), tlw(kw);
        // two full blocks or more: the transforms of the factors every block shares made once (as
        // a prepared divisor's) - B' (folded) for the cyclic q̂·B' on the NTT (the same length
        // there), I's top s words for q̂ = X·I where the plain transform is filled to 5/6 (where
        // not, the product's own truncated transform or wrap would cost less): each such product
        // a forward transform fewer from the second block on
        Karatsuba::NttImage ownB, ownI;
        size_t fullBlocks = (qn - t) / s + (t == s ? 1 : 0);
        if (!prepared && cfg.Share > 0 && fullBlocks >= (size_t)cfg.Share)
        {
            if (wrap && 8 * s >= n && mw >= cyclicFrom && Karatsuba::NttCyclicLength(mw) == mw)
            {
                ownB = Karatsuba::NttPrepare(bm, mw, true);
                if (ownB.L) bImage = &ownB;
            }
            size_t L = Karatsuba::NttCyclicLength(2 * s);   // the full product's transform: 2·(2s) digits
            if (L && s >= (size_t)cfg.Ntt / 2 && 6 * (2 * s) >= 5 * L)
            {
                ownI = Karatsuba::NttPrepare(CSpan(*inv).subspan(1, s), 2 * s, false);
                if (ownI.L) iImage = &ownI;
            }
        }
        for (size_t pos = n; pos < at.size(); pos += t, t = s)
        {
            // X = [R, next t words]
            Span xs = Span(x).subspan(0, n + t);
            std::copy(rem.begin(), rem.end(), xs.begin());
            std::copy(at.begin() + pos, at.begin() + pos + t, xs.begin() + n);
            Span qb = Span(quotient).subspan(1 + pos - n, t);
            bool last = pos + t == at.size();

            // q̂ = top t words of X · top t + 1 words of I, over β^t (kept below β^t). I's top word
            // v is 1 (2 for a power of two): X·I = X·v·β^t + X·I', I' its next t words - a t by t
            // product, whose length stays on the transform sizes (t + 1 words would not)
            Span p = Span(prod).subspan(0, 2 * t + 1);
            if (iImage && t == s) Karatsuba::NttMultiplyImage(xs.subspan(0, t), *iImage, p.subspan(1));
            else if (HighHalves && t >= (size_t)Karatsuba::MulHiThreshold && t < (size_t)cfg.HighHalvesBelow)
            {
                // only the top t words count: the high half alone (MultiplyHigh), one word longer
                // (both factors a zero word below) - its error then at most 1 in q̂'s lowest word
                Span ha = Span(hiA).subspan(0, t + 1), hb = Span(hiB).subspan(0, t + 1), hr = Span(hiR).subspan(0, t + 1);
                std::copy(xs.begin(), xs.begin() + t, ha.begin());
                std::copy(inv->begin() + 1, inv->begin() + 1 + t, hb.begin());
                ha[t] = hb[t] = 0;
                Karatsuba::MultiplyHigh(ha, hb, hr);
                std::copy(hr.begin(), hr.begin() + t, p.begin() + 1);
            }
            else Karatsuba::Multiply(xs.subspan(0, t), CSpan(*inv).subspan(1, t), p.subspan(1), cfg);
            p[0] = 0;
            for (uint64_t v = (*inv)[0]; v > 0; v--)
                p[0] += FullIntCore::Add(p.subspan(1, t), xs.subspan(0, t), p.subspan(1, t));
            if (p[0] != 0) std::fill(qb.begin(), qb.end(), ~0ull);
            else std::copy(p.begin() + 1, p.begin() + 1 + t, qb.begin());
            if (quotientOnly && last)
            {
                // q̂ is within a few units of the block's quotient: with the guard word (its
                // lowest) away from the boundaries, dropping it leaves the exact quotient
                uint64_t g = qb[t - 1];
                if (g < 16 || g > ~0ull - 16) return false;
                break;
            }

            // (a short block - the first one, a word or two - takes the direct n by t product: the
            // cyclic one would cost the whole transform)
            if (wrap && 8 * t >= n)
            {
                Karatsuba::FoldMod(xs, xm);
                if (bImage) Karatsuba::NttMultiplyImage(qb, *bImage, tm);
                else Karatsuba::MultiplyMod(bm, qb, tm, cyclicFrom, cfg);
                if (kw == CrtWords) LowProduct(bn, qb, tlw);
                else Karatsuba::MultiplyLow(bn, qb, tlw, cfg);
                bool negative = CrtResidue(xm, tm, CSpan(xs).subspan(xs.size() - kw), tlw, xv);   // R = X - T, |R| in xv
                size_t lv = xv.size();
                // R < 0: R += B', q̂ -= 1 (|R| > B' stays negative: |R| - B'; else B' - |R|)
                while (negative)
                {
                    Decrement(qb);
                    negative = FullIntCore::Sub(xv, bn, xv) > 0;
                }
                while (!IsZero(CSpan(xv).subspan(0, lv - n)) || CompareEqualLength(CSpan(xv).subspan(lv - n), bn) >= 0)
                {
                    FullIntCore::Sub(xv, bn, xv);
                    Increment(qb);
                }
                std::copy(xv.end() - n, xv.end(), rem.begin());
                continue;
            }

            if (t >= 2)
            {
                // T = q̂·B' only modulo β^(n+2) (the low half of the product, Mulders): R = X - T
                // is below 8·B' < β^(n+2) / 2 in size, its low n + 2 words give it back
                size_t ml = n + 2;
                Span tl = Span(tb).subspan(0, ml), xl = Span(x).subspan(0, ml);
                Karatsuba::MultiplyLow(bn, qb, tl, cfg);
                std::copy(xs.end() - ml, xs.end(), xl.begin());   // (xs starts at x: overlapping copy forward)
                bool negative = SignedLow(xl, tl);                // R = X - T, |R| in xl
                while (negative)
                {
                    Decrement(qb);
                    negative = FullIntCore::Sub(xl, bn, xl) > 0;
                }
                while (!IsZero(CSpan(xl).subspan(0, 2)) || CompareEqualLength(CSpan(xl).subspan(2), bn) >= 0)
                {
                    FullIntCore::Sub(xl, bn, xl);
                    Increment(qb);
                }
                std::copy(xl.end() - n, xl.end(), rem.begin());
                continue;
            }

            // T = q̂·B';  q̂ -= 1 while T > X;  R = X - T;  q̂ += 1 while R >= B'
            Span tt = Span(tb).subspan(0, n + t);
            Karatsuba::Multiply(bn, qb, tt, cfg);
            while (FullIntCore::Compare(tt, xs) > 0)
            {
                FullIntCore::Sub(tt, bn, tt);
                Decrement(qb);
            }
            FullIntCore::Sub(xs, tt, xs);
            while (!IsZero(xs.subspan(0, t)) || CompareEqualLength(xs.subspan(t), bn) >= 0)
            {
                FullIntCore::Sub(xs, bn, xs);
                Increment(qb);
            }
            std::copy(xs.begin() + t, xs.end(), rem.begin());
        }
    }

    // q: the low q.size() words (the quotient fits; any words above are zero); quotientOnly: without
    // the guard word
    CSpan qv = CSpan(quotient).subspan(0, quotient.size() - (quotientOnly ? 1 : 0));
    if (q.size() >= qv.size()) std::copy(qv.begin(), qv.end(), q.end() - qv.size());
    else std::copy(qv.end() - q.size(), qv.end(), q.begin());
    if (!quotientOnly) Finish(rem, sigma, r);
    return true;
}

std::vector<uint64_t> NewtonDivision::Inverse(CSpan d, int inverseBase)
{
    return Inverse(d, inverseBase, (size_t)SettingsSnapshot::Current().Cyclic);
}

std::vector<uint64_t> NewtonDivision::Inverse(CSpan d, int inverseBase, size_t cyclicFrom)
{
    return Inverse(d, inverseBase, cyclicFrom, SettingsSnapshot::Current());
}

std::vector<uint64_t> NewtonDivision::Inverse(CSpan d, int inverseBase, size_t cyclicFrom, const SettingsSnapshot& cfg)
{
    size_t s = d.size();
    if (s <= (size_t)inverseBase || s < 4)
    {
        // floor(β^(2s) / D): the quotient has s + 2 words, the top one zero
        Words num(2 * s + 1), qq(s + 2), rr(s + 2);
        num[0] = 1;
        FullIntCore::Div(num, d, qq, rr);
        return Words(qq.begin() + 1, qq.end());
    }

    size_t h = s / 2 + 1;
    Words ih = Inverse(d.subspan(0, h), inverseBase, cyclicFrom, cfg);   // h + 1 words

    // e = β^(s+h) - D·Ih  (|e| < β^(s+2))
    bool eNegative;
    Words p;
    CSpan et;
    // (below cyclicFrom too where s fills the transform to 7/8: CyclicFullFrom)
    size_t cf = cyclicFrom;
    if (s < cf && cfg.CyclicFull > 0 && s >= (size_t)cfg.CyclicFull && 7 * Karatsuba::MulModLength(s, s) <= 8 * s) cf = s;
    if (s >= cf)
    {
        // long: D·Ih only modulo β^m - 1 (m >= s) and its low CrtWords words: e = β^(s+h) - P
        // (β^((s+h) mod m) there, its low words 0), |e| < β^(s+2) < β^(m+k) / 2 (CrtResidue)
        size_t m = Karatsuba::MulModLength(s, cf);
        Words pm(m), xm(m);
        Karatsuba::MultiplyMod(d, ih, pm, cf, cfg);
        xm[m - 1 - (s + h) % m] = 1;
        uint64_t pl[CrtWords], zl[CrtWords] = {};
        LowProduct(d, ih, Span(pl, CrtWords));
        p.assign(m + CrtWords, 0);
        eNegative = CrtResidue(xm, pm, CSpan(zl, CrtWords), CSpan(pl, CrtWords), p);
        // Ih·e/β^(2h): e without its low h - 1 words (the error that drops is below 2/β)
        et = DeleteZeros(CSpan(p).subspan(0, p.size() - (h - 1)));
    }
    else
    {
        p.assign(s + h + 1, 0);
        Karatsuba::Multiply(d, ih, p, cfg);
        eNegative = p[0] != 0;
        if (eNegative) p[0]--;                                        // |e| = P - β^(s+h)
        else NegateLow(Span(p).subspan(1));                           // |e| = β^(s+h) - P
        // Ih·e/β^(2h): e without its low h - 1 words (the error that drops is below 2/β)
        et = DeleteZeros(CSpan(p).subspan(0, s + 2));
    }

    Words inv(s + 1);
    std::copy(ih.begin(), ih.end(), inv.begin());
    if (et.size() == 1 && et[0] == 0) return inv;
    // Ih·e with Ih's top word v (1, or 2 for a power of two) apart: e·v·β^h + Ih'·e
    size_t le = et.size();
    Words c(ih.size() + le);
    if (HighHalves && h >= (size_t)Karatsuba::MulHiThreshold && h < (size_t)cfg.HighHalvesBelow && le <= h + 1 && le + 2 >= h)
    {
        // only c's top le + 1 words count (the low h words of Ih'·e drop but for their carry):
        // the high half alone, square (the shorter factor zero words above) and a word longer
        // (g zero words below both: ⌊Ih'·e / β^(h-1)⌋), its error then at most 1 in c's word le
        size_t n0 = std::max(h, le), g = n0 - h + 1, n = n0 + g;
        Words ha(n), hb(n), hr(n);
        std::copy(ih.begin() + 1, ih.end(), ha.begin() + (n0 - h));
        std::copy(et.begin(), et.end(), hb.begin() + (n0 - le));
        Karatsuba::MultiplyHigh(ha, hb, hr);
        std::copy(hr.end() - (le + 1), hr.end() - 1, c.begin() + 1);
    }
    else Karatsuba::Multiply(CSpan(ih).subspan(1), et, Span(c).subspan(1), cfg);
    for (uint64_t v = ih[0]; v > 0; v--)
        c[0] += FullIntCore::Add(Span(c).subspan(1, le), et, Span(c).subspan(1, le));
    CSpan cs = DeleteZeros(CSpan(c).subspan(0, c.size() - (h + 1)));   // / β^(h+1)
    if (cs.size() == 1 && cs[0] == 0) return inv;
    if (eNegative) FullIntCore::Sub(inv, cs, inv);
    else FullIntCore::Add(inv, cs, inv);
    return inv;
}

}  // namespace fullnumerics
