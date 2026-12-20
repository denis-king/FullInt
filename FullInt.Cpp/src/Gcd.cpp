// The greatest common divisor, as FullInt.Core/FullInt.Gcd.cs. One word: binary (shifts and
// subtractions). Longer: Lehmer's algorithm - the Euclidean quotients are found from the top bits
// of both numbers (62 bits; 128 from GcdDoubleFrom words), their product is gathered in four
// cofactors (up to 31 bits; 62), and one pass over the whole numbers applies them (that many bits
// off each number a pass). Any matrix of determinant ±1 keeps the gcd, so a quotient that the top
// bits got wrong costs only progress, never the result: the new numbers are taken as absolute
// values. The numbers are worked in place as little-endian words.
#include <fullnumerics/FullInt.h>
#include <fullnumerics/FullHelper.h>

#include <algorithm>
#include <bit>
#include <cstdint>
#include <cstdlib>
#include <utility>
#include <vector>

namespace fullnumerics
{

// from this length a pass gathers its cofactors from 128 bits (62-bit cofactors: half the passes
// over the numbers, dearer steps); below, from 62 bits (31-bit cofactors, steps of one division).
// Tests move it to run either way.
int GcdDoubleFrom = 96;

namespace
{

constexpr uint64_t Limit = 1ull << 62;   // the cofactors stay below it
constexpr double Two64 = 18446744073709551616.0;

using Words = std::vector<uint64_t>;

uint64_t GcdWords(uint64_t a, uint64_t b)
{
    if (a == 0) return b;
    if (b == 0) return a;
    int k = std::countr_zero(a | b);
    a >>= std::countr_zero(a);
    do
    {
        b >>= std::countr_zero(b);
        if (a > b) std::swap(a, b);
        b -= a;
    } while (b != 0);
    return a << k;
}

int Length(const Words& x, int n)
{
    while (n > 1 && x[n - 1] == 0) n--;
    return n;
}

int Compare(const Words& x, int nx, const Words& y, int ny)
{
    if (nx != ny) return nx < ny ? -1 : 1;
    for (int i = nx - 1; i >= 0; i--)
        if (x[i] != y[i]) return x[i] < y[i] ? -1 : 1;
    return 0;
}

bool Less(uint64_t ah, uint64_t al, uint64_t bh, uint64_t bl) { return ah < bh || (ah == bh && al < bl); }

void Sub(uint64_t& ah, uint64_t& al, uint64_t bh, uint64_t bl)
{
    uint64_t lo = al - bl;
    ah = ah - bh - (al < bl ? 1 : 0);
    al = lo;
}

// bits [shift, shift + 62) of x (zeros above n words)
uint64_t Bits62(const Words& x, int n, int shift)
{
    int w = shift >> 6, b = shift & 63;
    uint64_t lo = w < n ? x[w] >> b : 0;
    if (b > 2 && w + 1 < n) lo |= x[w + 1] << (64 - b);
    return lo & ((1ull << 62) - 1);
}

// bits [shift, shift + 128) of x (zeros above n words)
void Top128(const Words& x, int n, int shift, uint64_t& hi, uint64_t& lo)
{
    int w = shift >> 6, b = shift & 63;
    uint64_t w0 = w < n ? x[w] : 0, w1 = w + 1 < n ? x[w + 1] : 0, w2 = w + 2 < n ? x[w + 2] : 0;
    if (b == 0)
    {
        lo = w0;
        hi = w1;
    }
    else
    {
        lo = (w0 >> b) | (w1 << (64 - b));
        hi = (w1 >> b) | (w2 << (64 - b));
    }
}

// the long way, for quotients of 2^50 and more (the caller stops at 2^62 anyway)
bool DivideExact(uint64_t ah, uint64_t al, uint64_t bh, uint64_t bl, uint64_t& q, uint64_t& rh, uint64_t& rl)
{
    q = 0;
    rh = ah;
    rl = al;
    if (bh == 0)
    {
        if (rh >= bl) return false;   // the quotient takes more than a word
        q = FullHelper::Div128(rh, rl, bl, &rl);
        rh = 0;
        return true;
    }
    // bh > 0: the quotient fits in a word. Estimate it from b's top word, normalized (at most 2
    // too large), then correct
    int s = std::countl_zero(bh);
    uint64_t bn = s == 0 ? bh : (bh << s) | (bl >> (64 - s));
    uint64_t a2 = s == 0 ? 0 : rh >> (64 - s);
    uint64_t a1 = s == 0 ? rh : (rh << s) | (rl >> (64 - s));
    uint64_t rem;
    uint64_t qhat = a2 >= bn ? ~0ull : FullHelper::Div128(a2, a1, bn, &rem);
    while (true)
    {
        uint64_t p0, p1b;
        uint64_t p1a = FullHelper::BigMul(qhat, bl, &p0);
        uint64_t p2 = FullHelper::BigMul(qhat, bh, &p1b);
        uint64_t p1 = p1a + p1b;
        if (p1 < p1a) p2++;
        if (p2 == 0 && !Less(rh, rl, p1, p0))
        {
            Sub(rh, rl, p1, p0);
            q = qhat;
            return true;
        }
        qhat--;
    }
}

// q = floor(a / b), r = a - q·b for 128-bit a >= b > 0; false when q would not fit in a word. The
// quotient from doubles (53 bits: below 2^50 it is off by at most 1), then one correction, nearly
// never taken: no branch on the quotient's value to mispredict.
bool Divide(uint64_t ah, uint64_t al, uint64_t bh, uint64_t bl, uint64_t& q, uint64_t& rh, uint64_t& rl)
{
    double fq = ((double)ah * Two64 + (double)al) / ((double)bh * Two64 + (double)bl);
    if (fq < (double)(1ull << 50))
    {
        q = (uint64_t)fq;
        uint64_t pl, hl;
        uint64_t ph = FullHelper::BigMul(q, bl, &pl);
        uint64_t hh = FullHelper::BigMul(q, bh, &hl);
        ph += hl;
        if (hh == 0 && ph >= hl)   // q·b fits in 128 bits
        {
            rl = al - pl;
            rh = ah - ph - (al < pl ? 1 : 0);
            bool over = ah < ph || (ah == ph && al < pl);   // q·b > a: one too many
            if (!over)
            {
                if (!Less(rh, rl, bh, bl)) { Sub(rh, rl, bh, bl); q++; }   // one too few
                return true;
            }
            uint64_t lo = rl + bl;   // add b back
            rh = rh + bh + (lo < bl ? 1 : 0);
            rl = lo;
            q--;
            return true;
        }
    }
    return DivideExact(ah, al, bh, bl, q, rh, rl);
}

// the cofactors from the top 128 bits (magnitudes: their signs alternate with the steps)
void Cofactors128(const Words& u, int nu, const Words& v, int nv, uint64_t& a, uint64_t& b, uint64_t& c, uint64_t& d)
{
    int bits = (nu - 1) * 64 + (64 - std::countl_zero(u[nu - 1]));
    int shift = std::max(bits - 128, 0);
    bool exact = shift == 0;   // the top bits are the whole numbers
    uint64_t ah, al, bh, bl;
    Top128(u, nu, shift, ah, al);
    Top128(v, nv, shift, bh, bl);
    a = 1; b = 0; c = 0; d = 1;
    while (true)
    {
        // a remainder of at least 66 bits: its quotient is (nearly always) the whole numbers' one
        if (exact ? (bh | bl) == 0 : bh < 4) break;
        uint64_t q, rh, rl;
        if (!Divide(ah, al, bh, bl, q, rh, rl) || q >= Limit) break;
        // |c'| = |a| + q·|c|, |d'| = |b| + q·|d|, both below 2^62
        uint64_t nc, nd;
        uint64_t hc = FullHelper::BigMul(q, c, &nc), hd = FullHelper::BigMul(q, d, &nd);
        if ((hc | hd) != 0 || nc >= Limit || nd >= Limit) break;
        nc += a;
        nd += b;
        if (nc >= Limit || nd >= Limit) break;
        a = c; c = nc;
        b = d; d = nd;
        ah = bh; al = bl; bh = rh; bl = rl;
    }
}

// the cofactors from the top 62 bits: Knuth's algorithm L, the quotients that the top bits and the
// whole numbers share
void Cofactors62(const Words& u, int nu, const Words& v, int nv, uint64_t& a, uint64_t& b, uint64_t& c, uint64_t& d)
{
    int shift = (nu - 1) * 64 + (64 - std::countl_zero(u[nu - 1])) - 62;
    uint64_t uh = Bits62(u, nu, shift), vh = Bits62(v, nv, shift);
    int64_t sa = 1, sb = 0, sc = 0, sd = 1;
    while (true)
    {
        int64_t vc = (int64_t)vh + sc, vd = (int64_t)vh + sd;
        if (vc <= 0 || vd <= 0) break;
        int64_t q = ((int64_t)uh + sa) / vc;
        if (q != ((int64_t)uh + sb) / vd) break;
        int64_t t = sa - q * sc; sa = sc; sc = t;
        t = sb - q * sd; sb = sd; sd = t;
        uint64_t tu = uh - (uint64_t)q * vh; uh = vh; vh = tu;
    }
    a = (uint64_t)std::llabs(sa); b = (uint64_t)std::llabs(sb); c = (uint64_t)std::llabs(sc); d = (uint64_t)std::llabs(sd);
}

// the top word; a negative result (the signs of the step count, or a top quotient off) negated
void Finish(Words& r, int n, int64_t top)
{
    r[n] = (uint64_t)top;
    if (top < 0)
    {
        uint64_t carry = 1;
        for (int i = 0; i <= n; i++)
        {
            uint64_t w = ~r[i] + carry;
            carry = carry == 1 && w == 0 ? 1 : 0;
            r[i] = w;
        }
    }
}

// r1 = |a·x - b·y|, r2 = |d·y - c·x| over n words and a top word; a, b, c, d < 2^62. One loop for
// both: each word a·x - b·y (both below 2^126: the difference fits a signed 128 bits) plus the
// signed carry of the word below - one carry chain a row.
void Combine(const Words& x, const Words& y, int n, uint64_t a, uint64_t b, uint64_t c, uint64_t d, Words& r1, Words& r2)
{
    int64_t k1 = 0, k2 = 0;
    for (int i = 0; i < n; i++)
    {
        uint64_t xi = x[i], yi = y[i];
        uint64_t la, lb, lc, ld;
        uint64_t ha = FullHelper::BigMul(xi, a, &la);
        uint64_t hb = FullHelper::BigMul(yi, b, &lb);
        uint64_t lo = la - lb;
        uint64_t hi = ha - hb - (la < lb ? 1 : 0);
        uint64_t w = lo + (uint64_t)k1;
        hi += (uint64_t)(k1 >> 63) + (w < lo ? 1 : 0);
        r1[i] = w;
        k1 = (int64_t)hi;
        uint64_t hd = FullHelper::BigMul(yi, d, &ld);
        uint64_t hc = FullHelper::BigMul(xi, c, &lc);
        lo = ld - lc;
        hi = hd - hc - (ld < lc ? 1 : 0);
        w = lo + (uint64_t)k2;
        hi += (uint64_t)(k2 >> 63) + (w < lo ? 1 : 0);
        r2[i] = w;
        k2 = (int64_t)hi;
    }
    Finish(r1, n, k1);
    Finish(r2, n, k2);
}

// One Lehmer pass (u >= v, v of two words or more); false when the top bits give no quotient or
// the pass would not shrink u (then a division step).
bool LehmerStep(Words& u, int& nu, Words& v, int& nv, Words& t1, Words& t2)
{
    uint64_t a, b, c, d;
    if (nu >= GcdDoubleFrom) Cofactors128(u, nu, v, nv, a, b, c, d);
    else Cofactors62(u, nu, v, nv, a, b, c, d);
    if (b == 0) return false;
    // (u, v) = ±(a·u - b·v), ±(d·v - c·u) over u's current words (v is zero above its own: written
    // so by the pass before)
    Combine(u, v, nu, a, b, c, d, t1, t2);
    int n1 = Length(t1, nu + 1), n2 = Length(t2, nu + 1);
    if (Compare(t1, n1, t2, n2) < 0)
    {
        std::swap(t1, t2);
        std::swap(n1, n2);
    }
    if (Compare(t1, n1, u, nu) >= 0) return false;   // no progress (top bits far off): divide
    std::swap(u, t1);
    std::swap(v, t2);
    nu = n1;
    nv = n2;
    return true;
}

FullInt FromLsf(const Words& x, int n)
{
    return FullInt::FromWords(std::span<const uint64_t>(x.data(), (size_t)n), WordOrder::LeastSignificantFirst);
}

}  // namespace

FullInt GreatestCommonDivisor(const FullInt& left, const FullInt& right)
{
    if (left.IsZero()) return Abs(right);
    if (right.IsZero()) return Abs(left);
    Words u = left.ToWords(WordOrder::LeastSignificantFirst);
    Words v = right.ToWords(WordOrder::LeastSignificantFirst);
    int nu = Length(u, (int)u.size()), nv = Length(v, (int)v.size());
    if (nu == 1 && nv == 1) return FullInt(GcdWords(u[0], v[0]));
    size_t n = std::max(u.size(), v.size()) + 1;   // u, v, t1, t2 trade places: one length (a word to spare)
    u.resize(n);
    v.resize(n);
    if (Compare(u, nu, v, nv) < 0)
    {
        std::swap(u, v);
        std::swap(nu, nv);
    }
    Words t1(n), t2(n);
    while (nv > 1)
    {
        if (nu - nv >= 2 || !LehmerStep(u, nu, v, nv, t1, t2))
        {
            // a large quotient: one division (u, v) = (v, u mod v)
            FullInt r = FromLsf(u, nu) % FromLsf(v, nv);
            std::swap(u, v);
            nu = nv;
            if (r.IsZero()) return FromLsf(u, nu);
            Words rw = r.ToWords(WordOrder::LeastSignificantFirst);
            std::fill(v.begin(), v.end(), 0);
            std::copy(rw.begin(), rw.end(), v.begin());
            nv = Length(v, (int)rw.size());
        }
    }
    // v is one word: u mod v by words, then binary
    if (v[0] == 0) return FromLsf(u, nu);
    uint64_t dv = v[0], rem = 0;
    for (int i = nu - 1; i >= 0; i--) FullHelper::Div128(rem, u[i], dv, &rem);
    return FullInt(GcdWords(dv, rem));
}

FullInt LeastCommonMultiple(const FullInt& left, const FullInt& right)
{
    if (left.IsZero() || right.IsZero()) return FullInt();
    return Abs(left) / GreatestCommonDivisor(left, right) * Abs(right);
}

}  // namespace fullnumerics
