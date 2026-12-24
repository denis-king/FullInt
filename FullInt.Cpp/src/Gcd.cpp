// The greatest common divisor, as FullInt.Core/FullInt.Gcd.cs. One word: binary (shifts and
// subtractions). Longer: Lehmer's algorithm - the Euclidean quotients are found from the top bits
// of both numbers, their product is gathered in four cofactors (up to 31 bits; 62 from
// GcdDoubleFrom words, in two halves: see Cofactors2x), and one pass over the whole numbers applies
// them (that many bits off each number a pass). Any matrix of determinant ±1 keeps the gcd, so a
// quotient that the top bits got wrong costs only progress, never the result: the new numbers are
// taken as absolute values. The numbers are worked in place as little-endian words.
#include <fullnumerics/FullInt.h>
#include <fullnumerics/FullHelper.h>
#include "HalfGcd.h"

#include <algorithm>
#include <cassert>
#include <bit>
#include <cstdint>
#include <cstdlib>
#include <utility>
#include <vector>

namespace fullnumerics
{

// The thresholds live in detail (not part of the API, tests move them through extern).
namespace detail
{
// from this length a pass gathers 62-bit cofactors in two halves (half the passes over the numbers);
// below, 31-bit ones from the top 62 bits. Tests move it to run either way.
int GcdDoubleFrom = 3;

// the Jacobi symbol from this length along Euclid's remainder sequence (JacobiTrack's rule, the
// gcd's passes with sure quotients, in two halves from JacobiDoubleFrom words); below, by the linear
// steps. Tests move them.
int JacobiEuclidFrom = 2;
int JacobiDoubleFrom = 3;
}  // namespace detail
using detail::GcdDoubleFrom;
using detail::JacobiEuclidFrom;
using detail::JacobiDoubleFrom;


namespace
{

constexpr uint64_t Limit = 1ull << 62;   // the cofactors stay below it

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

// Knuth's algorithm L on two 62-bit values: the quotients that every pair in [uh, uh + 1) x
// [vh, vh + 1) shares, the cofactors signed (up to about 31 bits)
void KnuthL(uint64_t uh, uint64_t vh, int64_t& sa, int64_t& sb, int64_t& sc, int64_t& sd)
{
    sa = 1; sb = 0; sc = 0; sd = 1;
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
}

uint64_t Magnitude(int64_t x) { return x < 0 ? 0 - (uint64_t)x : (uint64_t)x; }

// the cofactors from the top 62 bits (magnitudes: their signs alternate with the steps)
void Cofactors62(const Words& u, int nu, const Words& v, int nv, uint64_t& a, uint64_t& b, uint64_t& c, uint64_t& d)
{
    int shift = (nu - 1) * 64 + (64 - std::countl_zero(u[nu - 1])) - 62;
    int64_t sa, sb, sc, sd;
    KnuthL(Bits62(u, nu, shift), Bits62(v, nv, shift), sa, sb, sc, sd);
    a = Magnitude(sa); b = Magnitude(sb); c = Magnitude(sc); d = Magnitude(sd);
}

// s·X + t·Y mod 2^128, X and Y of 128 bits (h:l)
void Row128(int64_t s, int64_t t, uint64_t xh, uint64_t xl, uint64_t yh, uint64_t yl, uint64_t& rh, uint64_t& rl)
{
    uint64_t pl, ql;
    uint64_t ph = FullHelper::BigMul(Magnitude(s), xl, &pl) + Magnitude(s) * xh;
    uint64_t qh = FullHelper::BigMul(Magnitude(t), yl, &ql) + Magnitude(t) * yh;
    if (s < 0) { ph = ~ph + (pl == 0 ? 1 : 0); pl = 0 - pl; }
    if (t < 0) { qh = ~qh + (ql == 0 ? 1 : 0); ql = 0 - ql; }
    rl = pl + ql;
    rh = ph + qh + (rl < pl ? 1 : 0);
}

// 62-bit cofactors at the price of 31-bit ones: algorithm L on the top 62 of the top 128 bits, its
// matrix applied to those 128 bits (exact but for the cut-off low parts: an error below 2^31 of
// the 128-bit unit, while the values keep about 97 bits), then algorithm L again on the top 62
// bits of the results - taken only when they have 35 bits or more below them, so the error stays
// under their last bit - and the two matrices multiplied (Euclidean steps both: the signs of the
// entries alternate, their magnitudes add). Hardly ever a quotient of the second half is off
// (the error moves the bounds of algorithm L by a fraction of the last bit); that costs progress
// only, as any wrong step here. u of more than 128 bits.
void Cofactors2x(const Words& u, int nu, const Words& v, int nv, uint64_t& a, uint64_t& b, uint64_t& c, uint64_t& d)
{
    int shift = (nu - 1) * 64 + (64 - std::countl_zero(u[nu - 1])) - 128;
    uint64_t uh, ul, vh, vl;
    Top128(u, nu, shift, uh, ul);
    Top128(v, nv, shift, vh, vl);
    int64_t sa, sb, sc, sd;
    KnuthL(uh >> 2, vh >> 2, sa, sb, sc, sd);
    a = Magnitude(sa); b = Magnitude(sb); c = Magnitude(sc); d = Magnitude(sd);
    if (sb == 0) return;
    uint64_t ph, pl, qh, ql;
    Row128(sa, sb, uh, ul, vh, vl, ph, pl);
    Row128(sc, sd, uh, ul, vh, vl, qh, ql);
    if (ph == 0 || (int64_t)ph < 0 || (int64_t)qh < 0) return;   // (not seen: the first half alone)
    int s2 = (128 - std::countl_zero(ph)) - 62;
    if (s2 < 35) return;
    uint64_t u2 = s2 >= 64 ? ph >> (s2 - 64) : (ph << (64 - s2)) | (pl >> s2);
    uint64_t v2 = s2 >= 64 ? qh >> (s2 - 64) : (qh << (64 - s2)) | (ql >> s2);
    int64_t ta, tb, tc, td;
    KnuthL(u2, v2, ta, tb, tc, td);
    if (tb == 0) return;
    auto entry = [](int64_t p, int64_t q, int64_t r, int64_t s, uint64_t& out)   // |p·q| + |r·s| below Limit
    {
        uint64_t l1, l2;
        uint64_t h1 = FullHelper::BigMul(Magnitude(p), Magnitude(q), &l1), h2 = FullHelper::BigMul(Magnitude(r), Magnitude(s), &l2);
        out = l1 + l2;
        return (h1 | h2) == 0 && out >= l1 && out < Limit;
    };
    uint64_t na, nb, nc, nd;
    if (!entry(ta, sa, tb, sc, na) || !entry(ta, sb, tb, sd, nb) || !entry(tc, sa, td, sc, nc) || !entry(tc, sb, td, sd, nd))
        return;   // (not seen: the first half alone)
    a = na; b = nb; c = nc; d = nd;
}

// a negative result (two's complement over n + 1 words) negated; whether it was
bool Finish(Words& r, int n)
{
    if ((int64_t)r[n] >= 0) return false;
    uint64_t carry = 1;
    for (int i = 0; i <= n; i++)
    {
        uint64_t w = ~r[i] + carry;
        carry = carry == 1 && w == 0 ? 1 : 0;
        r[i] = w;
    }
    return true;
}

// x - y - borrow, the borrow out in borrow (0 / 1)
inline uint64_t SubB(uint64_t x, uint64_t y, unsigned char& borrow)
{
#if defined(_MSC_VER) && defined(_M_X64)
    uint64_t r;
    borrow = _subborrow_u64(borrow, x, y, &r);
    return r;
#else
    uint64_t r = x - y, t = r - borrow;
    borrow = (unsigned char)((x < y) | (r < borrow));
    return t;
#endif
}

// r1 = |a·x - b·y|, r2 = |d·y - c·x| over n words and a top word; a, b, c, d < 2^62. One loop
// for both, unsigned: each product's low word plus the carry word of the one below (a carry
// chain a product), the two rows' sums subtracted with a borrow chain; a negative result (the
// signs of the step count, or a top quotient off) negated at the end. Returns which were (bit 0
// r1, bit 1 r2).
int Combine(const Words& x, const Words& y, int n, uint64_t a, uint64_t b, uint64_t c, uint64_t d, Words& r1, Words& r2)
{
    uint64_t ka = 0, kb = 0, kc = 0, kd = 0;
    unsigned char b1 = 0, b2 = 0;
    for (int i = 0; i < n; i++)
    {
        uint64_t xi = x[i], yi = y[i], la, lb, lc, ld;
        unsigned char k = 0;
        uint64_t ha = FullHelper::BigMul(xi, a, &la);
        uint64_t s = FullHelper::AddC(la, ka, k); ka = ha + k; k = 0;
        uint64_t hb = FullHelper::BigMul(yi, b, &lb);
        uint64_t t = FullHelper::AddC(lb, kb, k); kb = hb + k; k = 0;
        r1[i] = SubB(s, t, b1);
        uint64_t hd = FullHelper::BigMul(yi, d, &ld);
        s = FullHelper::AddC(ld, kd, k); kd = hd + k; k = 0;
        uint64_t hc = FullHelper::BigMul(xi, c, &lc);
        t = FullHelper::AddC(lc, kc, k); kc = hc + k;
        r2[i] = SubB(s, t, b2);
    }
    r1[n] = SubB(ka, kb, b1);
    r2[n] = SubB(kd, kc, b2);
    return (Finish(r1, n) ? 1 : 0) | (Finish(r2, n) ? 2 : 0);
}

// One Lehmer pass (u >= v, v of two words or more); false when the top bits give no quotient or
// the pass would not shrink u (then a division step).
bool LehmerStep(Words& u, int& nu, Words& v, int& nv, Words& t1, Words& t2)
{
    uint64_t a, b, c, d;
    if (nu >= GcdDoubleFrom && nu >= 3) Cofactors2x(u, nu, v, nv, a, b, c, d);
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

// w = |v| low word first over size words (the buffer reused: no allocation once it is long enough)
void Fill(Words& w, size_t size, const FullInt& v, int& n)
{
    w.assign(size, 0);
    auto m = v.Words();
    size_t k = m.size();
    for (size_t i = 0; i < k; i++) w[i] = m[k - 1 - i];
    n = Length(w, (int)k);
}

FullInt FromLsf(const Words& x, int n)
{
    return FullInt::FromWords(std::span<const uint64_t>(x.data(), (size_t)n), WordOrder::LeastSignificantFirst);
}

// ---- the Jacobi symbol, Lehmer's way (as Gcd.Jacobi in FullInt.Core/FullInt.Gcd.cs) ----
//
// s·(x/y) for y odd, x >= 0, by steps that are all linear in (x, y), so that they gather into
// cofactors as the gcd's do:
//   x >= y               x = x mod y
//   x < y, x odd         the reciprocity law: (x/y) = ±(y/x) (- when both are 3 mod 4), swap
//   x < y, x ≡ 0 mod 4   y = y mod x       ((x/y) has period x in y, and y stays odd)
//   x < y, x ≡ 2 mod 4   y = y mod 4x      (period 4x), then once y < 4x:
//                        x = y - x, odd   ((x/y) = (-1/y)·((y - x)/y): - when y ≡ 3 mod 4)
// Each sign comes from the low bits, each quotient and comparison from the top ones: the steps are
// taken from the top 62 bits - each kept only when the interval of the true value (the top bits ±
// the cofactors' error) gives one answer - and applied to the whole numbers by one pass (Combine),
// the low words followed exactly through the steps.

// One pass of the steps from the top 62 bits; false when not one step could be told (then the
// exact step). y odd, of two words or more.
bool JacobiPass(Words& x, int& nx, Words& y, int& ny, Words& t1, Words& t2, int& s)
{
    int n = std::max(nx, ny);
    const Words& top = nx > ny || (nx == ny && x[nx - 1] > y[ny - 1]) ? x : y;
    int shift = (n - 1) * 64 + (64 - std::countl_zero(top[n - 1])) - 62;
    // the top bits: x / 2^shift = xh + an error below ex = |ax| + |bx| (likewise y), with
    // x = ax·X + bx·Y, y = ay·X + by·Y over the numbers at the pass's start
    int64_t xh = (int64_t)Bits62(x, nx, shift), yh = (int64_t)Bits62(y, ny, shift);
    if (xh < (int64_t(1) << 31) || yh < (int64_t(1) << 31)) return false;   // lengths far apart: the exact step
    constexpr int64_t Cap = int64_t(Limit >> 2);
    int64_t ax = 1, bx = 0, ay = 0, by = 1;
    uint64_t lx = x[0], ly = y[0];
    int sign = s, steps = 0;
    auto abs = [](int64_t v) { return v < 0 ? -v : v; };
    // c - q·a and d - q·b stay below 2^61 (|a|, |b|, |c|, |d| < 2^60): q·max(|a|, |b|) < 2^60
    auto fits = [&](int64_t q, int64_t a, int64_t b)
    {
        int64_t m = std::max(abs(a), abs(b));
        return ((uint64_t)q | (uint64_t)m) < (uint64_t(1) << 30) || q <= Cap / std::max<int64_t>(m, 1);
    };
    while (true)
    {
        int64_t ex = abs(ax) + abs(bx), ey = abs(ay) + abs(by);
        int64_t xlo = xh - ex, ylo = yh - ey;
        if (xlo < 1 || ylo < 1) break;
        if (xh + ex < ylo)   // x < y for sure
        {
            if (lx & 1)   // reciprocity and swap
            {
                if ((lx & 3) == 3 && (ly & 3) == 3) sign = -sign;
                std::swap(ax, ay);
                std::swap(bx, by);
                std::swap(xh, yh);
                std::swap(lx, ly);
            }
            else
            {
                int64_t m = (lx & 3) == 0 ? 1 : 4;   // y mod x, or mod 4x
                int64_t q = (yh + ey) / xlo / m;    // floor(floor(a / b) / m) = floor(a / bm), and 4x might not fit
                if (q != (yh - ey) / (xh + ex) / m) break;
                if (q >= 1)
                {
                    int64_t mq = m * q;
                    if (!fits(mq, ax, bx)) break;
                    ay -= mq * ax; by -= mq * bx; yh -= mq * xh; ly -= (uint64_t)mq * lx;
                }
                else   // x ≡ 2 mod 4, x < y < 4x: x = y - x
                {
                    ax = ay - ax; bx = by - bx; xh = yh - xh; lx = ly - lx;
                    if ((ly & 3) == 3) sign = -sign;
                }
            }
        }
        else   // x = x mod y, when the quotient is sure
        {
            if (xlo < yh + ey) break;
            int64_t q = (xh + ex) / ylo;
            if (q != xlo / (yh + ey) || !fits(q, ay, by)) break;
            ax -= q * ay; bx -= q * by; xh -= q * yh; lx -= (uint64_t)q * ly;
        }
        if (abs(ax) >= Cap || abs(bx) >= Cap || abs(ay) >= Cap || abs(by) >= Cap)
            return false;   // never at 62 bits (the error stops a pass first): kept for safety
        steps++;
    }
    if (steps == 0) return false;
    // x' = |ax|·X - |bx|·Y in magnitude, y' = |by|·Y - |ay|·X: every value stays at most max(X, Y),
    // so no row has two positive cofactors (but (1, 0) and (0, 1)) nor two negative
    Combine(x, y, n, (uint64_t)abs(ax), (uint64_t)abs(bx), (uint64_t)abs(ay), (uint64_t)abs(by), t1, t2);
    std::swap(x, t1);
    std::swap(y, t2);
    nx = Length(x, n + 1);
    ny = Length(y, n + 1);
    assert(x[0] == lx && y[0] == ly);
    s = sign;
    return true;
}

void Load(Words& w, const FullInt& v, int& n)
{
    Words vw = v.ToWords(WordOrder::LeastSignificantFirst);
    std::fill(w.begin(), w.end(), 0);
    std::copy(vw.begin(), vw.end(), w.begin());
    n = Length(w, (int)vw.size());
}

// ---- the Jacobi symbol along Euclid's remainder sequence ----
//
// (u, v) -> (v, u - q·v) from (y, x mod y): the symbol follows from u, v and q mod 8 alone
// (JacobiTrack::Step, below, has the rule), so the gcd's Lehmer passes carry it - provided every
// quotient is the whole numbers' one. The rule as a table: index state << 3 | q mod 8, state = D << 6
// | U << 3 | V (U, V the residues mod 8; D: which of the two is the odd one the symbol is taken
// over); the entry the next state, bit 7 set when the sign turns.
struct JacobiTable
{
    uint8_t Next[1024] = {};
    constexpr JacobiTable()
    {
        auto two = [](int x) { return (x & 7) == 3 || (x & 7) == 5 ? -1 : 1; };
        for (int st = 0; st < 128; st++)
            for (int q = 0; q < 8; q++)
            {
                int D = st >> 6, u = (st >> 3) & 7, v = st & 7, S = 1;
                int r = (u - q * v) & 7;
                if (D == 1) D = 0;
                else if (v & 1)
                {
                    if ((u & 3) == 3 && (v & 3) == 3) S = -S;
                }
                else
                {
                    if ((v & 3) == 2)
                    {
                        int f = two(u) * two(r);
                        if (((v >> 1) & 3) == 3)
                        {
                            if ((u & 3) == 3) f = -f;
                            if ((r & 3) == 3) f = -f;
                        }
                        S *= f;
                    }
                    D = 1;
                }
                Next[st << 3 | q] = (uint8_t)((D << 6) | (v << 3) | r | (S < 0 ? 0x80 : 0));
            }
    }
};
constexpr JacobiTable Jt{};

// Euclid's steps on 62-bit tops whose error stays below the bound ex = |a| + |b| for x = a·X + b·Y
// over the values X, Y they started from (likewise y; Inflate: the tops carry an error of their own,
// below 1/16 of their last bit - the second half of a pass - and the bound is widened to e + e/8 + 1
// > e·17/16): a step only when its quotient is sure for every value in the intervals, so it is the
// whole numbers' one. The Jacobi state and the sign follow each step. The steps taken.
template <bool Inflate>
FULLINT_FORCEINLINE int SureSteps(int64_t xh, int64_t yh, int64_t& ra, int64_t& rb, int64_t& rc, int64_t& rd,
                                  unsigned& rstate, unsigned& rflip)
{
    int64_t a = 1, b = 0, c = 0, d = 1;
    unsigned state = rstate, flip = rflip;
    int steps = 0;
    auto abs = [](int64_t v) { return v < 0 ? -v : v; };
    auto bound = [&](int64_t p, int64_t q) { int64_t e = abs(p) + abs(q); return Inflate ? e + (e >> 3) + 1 : e; };
    while (true)
    {
        int64_t ey = bound(c, d), ylo = yh - ey;
        if (ylo < 1) break;
        int64_t ex = bound(a, b), xlo = xh - ex;
        if (xlo < ylo) break;   // (also a quotient that might be 0)
        int64_t q = (xh + ex) / ylo;
        if (q != xlo / (yh + ey)) break;
        // |a| + q·|c| and |b| + q·|d| stay below 2^62
        int64_t m = std::max(abs(c), abs(d));
        if (((uint64_t)q | (uint64_t)m) >= (uint64_t(1) << 30) && q > (int64_t(Limit >> 1)) / std::max<int64_t>(m, 1)) break;
        int64_t t = a - q * c; a = c; c = t;
        t = b - q * d; b = d; d = t;
        t = xh - q * yh; xh = yh; yh = t;
        unsigned e = Jt.Next[state << 3 | (unsigned)(q & 7)];
        flip ^= e >> 7;
        state = e & 0x7F;
        steps++;
    }
    ra = a; rb = b; rc = c; rd = d;
    rstate = state;
    rflip = flip;
    return steps;
}

// p·q + r·s exactly; false unless its magnitude is below Limit
bool MulAdd64(int64_t p, int64_t q, int64_t r, int64_t s, int64_t& out)
{
    uint64_t l1, l2;
    uint64_t h1 = FullHelper::BigMul(Magnitude(p), Magnitude(q), &l1), h2 = FullHelper::BigMul(Magnitude(r), Magnitude(s), &l2);
    if ((p < 0) != (q < 0)) { h1 = ~h1 + (l1 == 0 ? 1 : 0); l1 = 0 - l1; }
    if ((r < 0) != (s < 0)) { h2 = ~h2 + (l2 == 0 ? 1 : 0); l2 = 0 - l2; }
    uint64_t lo = l1 + l2, hi = h1 + h2 + (lo < l1 ? 1 : 0);
    int64_t v = (int64_t)lo;
    if (hi != (v < 0 ? ~uint64_t(0) : 0) || v >= (int64_t)Limit || v <= -(int64_t)Limit) return false;
    out = v;
    return true;
}

// One pass of sure Euclid steps over u >= v (v of two words or more, u at most a word longer), the
// state followed; in two halves from JacobiDoubleFrom words, as Cofactors2x - the second on the
// result's top bits with their own error under 1/16 of the last bit, the bound widened for it.
// false when no step is sure (then the exact step).
bool JacobiEuclidPass(Words& u, int& nu, Words& v, int& nv, Words& t1, Words& t2, unsigned& state, unsigned& flip)
{
    int bits = (nu - 1) * 64 + (64 - std::countl_zero(u[nu - 1]));
    int64_t a, b, c, d;
    unsigned st = state, fl = flip;
    if (SureSteps<false>((int64_t)Bits62(u, nu, bits - 62), (int64_t)Bits62(v, nv, bits - 62), a, b, c, d, st, fl) == 0)
        return false;
    if (nu >= JacobiDoubleFrom && bits > 128)
    {
        uint64_t uh, ul, vh, vl, ph, pl, qh, ql;
        Top128(u, nu, bits - 128, uh, ul);
        Top128(v, nv, bits - 128, vh, vl);
        Row128(a, b, uh, ul, vh, vl, ph, pl);
        Row128(c, d, uh, ul, vh, vl, qh, ql);
        // the error of (ph:pl) is below |a| + |b| of its last bit (likewise q): under 1/16 of the
        // last bit of its top 62 when 4 bits more lie below them
        uint64_t e = std::max(Magnitude(a) + Magnitude(b), Magnitude(c) + Magnitude(d));
        int s2 = (ph != 0 ? 128 - std::countl_zero(ph) : 64 - std::countl_zero(pl)) - 62;
        if ((int64_t)ph >= 0 && (int64_t)qh >= 0 && s2 >= (64 - std::countl_zero(e)) + 4)
        {
            int64_t x2 = (int64_t)(s2 >= 64 ? ph >> (s2 - 64) : (ph << (64 - s2)) | (pl >> s2));
            int64_t y2 = (int64_t)(s2 >= 64 ? qh >> (s2 - 64) : (qh << (64 - s2)) | (ql >> s2));
            int64_t a2, b2, c2, d2, na, nb, nc, nd;
            unsigned st2 = st, fl2 = fl;
            if (SureSteps<true>(x2, y2, a2, b2, c2, d2, st2, fl2) > 0
                && MulAdd64(a2, a, b2, c, na) && MulAdd64(a2, b, b2, d, nb) && MulAdd64(c2, a, d2, c, nc) && MulAdd64(c2, b, d2, d, nd))
            {
                a = na; b = nb; c = nc; d = nd;
                st = st2;
                fl = fl2;
            }
        }
    }
    // Euclidean steps: the entries alternate in sign, u' = |a|·u - |b|·v and v' = |d|·v - |c|·u in
    // magnitude, both exact remainders (u' > v' >= 0)
    Combine(u, v, nu, Magnitude(a), Magnitude(b), Magnitude(c), Magnitude(d), t1, t2);
    std::swap(u, t1);
    std::swap(v, t2);
    nu = Length(u, nu + 1);
    nv = Length(v, nu + 1);
    state = st;
    flip = fl;
    return true;
}

}  // namespace

namespace detail   // NumberTheory.cpp
{
int JacobiWords(uint64_t a, uint64_t n);

// s·(x/y): x >= 0, y odd (little-endian words), by the linear steps
int JacobiLinear(const std::vector<uint64_t>& xw, const std::vector<uint64_t>& yw, int s)
{
    size_t n = std::max(xw.size(), yw.size()) + 1;
    Words x(n), y(n), t1(n), t2(n);
    std::copy(xw.begin(), xw.end(), x.begin());
    std::copy(yw.begin(), yw.end(), y.begin());
    int nx = Length(x, (int)xw.size()), ny = Length(y, (int)yw.size());
    while (ny > 1)
    {
        if (nx == 1 && x[0] == 0) return 0;   // y > 1
        if (JacobiPass(x, nx, y, ny, t1, t2, s)) continue;
        // the exact step: a large quotient, or the top bits too short to tell
        FullInt xi = FromLsf(x, nx), yi = FromLsf(y, ny);
        if (xi >= yi) xi %= yi;
        else if (x[0] & 1)
        {
            if ((x[0] & 3) == 3 && (y[0] & 3) == 3) s = -s;
            std::swap(xi, yi);
        }
        else if ((x[0] & 3) == 0) yi %= xi;
        else if (yi > (xi << 2)) yi %= (xi << 2);
        else
        {
            xi = yi - xi;
            if ((y[0] & 3) == 3) s = -s;
        }
        Load(x, xi, nx);
        Load(y, yi, ny);
    }
    if (nx == 1 && x[0] == 0) return y[0] == 1 ? s : 0;
    uint64_t d = y[0], rem = 0;   // x mod y by words
    for (int i = nx - 1; i >= 0; i--) FullHelper::Div128(rem, x[i], d, &rem);
    return s * JacobiWords(rem, d);
}

// s·(x/y): x >= 0, y odd (little-endian words). From JacobiEuclidFrom words along Euclid's remainder
// sequence (u, v) = (y, x mod y), the symbol followed by the state (see JacobiTable): the gcd's passes
// with sure quotients; once v fits a word, (v/u) or (u/v) by words
int JacobiLehmer(const std::vector<uint64_t>& xw, const std::vector<uint64_t>& yw, int s)
{
    if ((int)std::max(xw.size(), yw.size()) < JacobiEuclidFrom) return JacobiLinear(xw, yw, s);
    int ny = Length(yw, (int)yw.size());
    size_t n = (size_t)ny + 1;
    thread_local Words u, v, t1, t2;   // one set a thread, reused (no allocation once long enough)
    u.assign(n, 0);
    v.assign(n, 0);
    t1.assign(n, 0);
    t2.assign(n, 0);
    std::copy(yw.begin(), yw.begin() + ny, u.begin());
    int nu = ny, nv;
    if (Compare(xw, Length(xw, (int)xw.size()), yw, ny) >= 0)
    {
        FullInt r = FromLsf(xw, Length(xw, (int)xw.size())) % FromLsf(yw, ny);
        Words rw = r.ToWords(WordOrder::LeastSignificantFirst);
        std::copy(rw.begin(), rw.end(), v.begin());
        nv = Length(v, (int)rw.size());
    }
    else
    {
        nv = Length(xw, (int)xw.size());
        std::copy(xw.begin(), xw.begin() + nv, v.begin());
    }
    if (nv == 1 && v[0] == 0) return nu == 1 && u[0] == 1 ? s : 0;
    unsigned state = (unsigned)((u[0] & 7) << 3 | (v[0] & 7)), flip = s < 0 ? 1 : 0;   // D = 0: S·(v/u), u odd
    while (nv > 1)
    {
        if (nu - nv < 2 && JacobiEuclidPass(u, nu, v, nv, t1, t2, state, flip)) continue;
        // a large quotient, or none sure: the exact step
        FullInt r, q = DivRem(FromLsf(u, nu), FromLsf(v, nv), r);
        unsigned e = Jt.Next[state << 3 | (unsigned)(q.IsZero() ? 0 : q.Words()[q.Length() - 1] & 7)];
        flip ^= e >> 7;
        state = e & 0x7F;
        std::swap(u, v);
        nu = nv;
        Words rw = r.ToWords(WordOrder::LeastSignificantFirst);
        std::fill(v.begin(), v.end(), 0);
        std::copy(rw.begin(), rw.end(), v.begin());
        nv = Length(v, (int)rw.size());
    }
    int sg = flip ? -1 : 1;
    uint64_t w = v[0];
    if (w == 0) return nu == 1 && u[0] == 1 ? sg : 0;
    if (state >> 6)   // D = 1: S·(u/v), v odd
    {
        uint64_t rem = 0;
        for (int i = nu - 1; i >= 0; i--) FullHelper::Div128(rem, u[i], w, &rem);
        return sg * JacobiWords(rem, w);
    }
    // D = 0: S·(v/u), u odd: v = 2^k·w', (2/u)^k, then the reciprocity law and u mod w' by words
    int k = std::countr_zero(w);
    w >>= k;
    if ((k & 1) && ((u[0] & 7) == 3 || (u[0] & 7) == 5)) sg = -sg;
    if ((w & 3) == 3 && (u[0] & 3) == 3) sg = -sg;
    if (w == 1) return sg;
    uint64_t rem = 0;
    for (int i = nu - 1; i >= 0; i--) FullHelper::Div128(rem, u[i], w, &rem);
    return sg * JacobiWords(rem, w);
}

// (x/y), y odd and long, 0 <= x < y: the half gcd brings them down, the symbol followed; Lehmer's
// way (JacobiLehmer) finishes
int JacobiHalf(const FullInt& x, const FullInt& y)
{
    FullInt u = y, v = x;
    auto low = [](const FullInt& z) { return z.IsZero() ? uint64_t(0) : z.Words()[z.Length() - 1]; };
    JacobiTrack t;
    t.U = (int)(low(u) & 7);
    t.V = (int)(low(v) & 7);
    while (!v.IsZero() && v.GetBitLength() > int64_t(64) * JacobiHalfFrom)
    {
        int64_t before = u.GetBitLength();
        if (before - v.GetBitLength() <= 128)
        {
            FullInt su = u, sv = v;
            JacobiTrack st = t;
            GcdReduce(u, v, &t, false);
            // a normalization that acted, or residues that differ from the numbers': a step was off
            if (t.Broken || t.U != (int)(low(u) & 7) || t.V != (int)(low(v) & 7))
            {
                u = std::move(su);   // Lehmer's way from the copy
                v = std::move(sv);
                t = st;
                break;
            }
            if (v.IsZero() || u.GetBitLength() < before) continue;
        }
        FullInt r, q = DivRem(u, v, r);
        t.Step(q.IsZero() ? 0 : q.Words()[q.Length() - 1]);
        u = std::move(v);
        v = std::move(r);
    }
    if (v.IsZero()) return u.IsOne() ? t.S : 0;   // D is 0 here (v even)
    std::vector<uint64_t> uw = u.ToWords(WordOrder::LeastSignificantFirst), vw = v.ToWords(WordOrder::LeastSignificantFirst);
    return t.D == 0 ? JacobiLehmer(vw, uw, t.S) : JacobiLehmer(uw, vw, t.S);
}
}  // namespace detail

// ---- the half gcd (as FullInt.Core/FullInt.HalfGcd.cs) ----
//
// For long numbers the Euclidean steps are found from the top half of the bits, recursively, and
// applied to the whole numbers by matrix products (Schönhage's idea, as in Brent and Zimmermann's
// Modern Computer Arithmetic, 1.6.3): O(M(n) log n) instead of the n² of Lehmer's passes.
// Reduce(a, b), a >= b >= 0 of n bits, gives a matrix M of determinant ±1 with (a', b') = M·(a, b),
// a' >= b' >= 0 and b' of about n/2 bits: the top n - n/2 bits reduced recursively (their matrix
// leaves about 3n/4 bits of the whole numbers), one division step, then the top part of the rest
// sized to leave about n/2. Below GcdLeafBits Lehmer's passes (Knuth's algorithm L) with the matrix
// kept as magnitudes. A top part's last steps can go wrong; the stop keeps a word's margin, and the
// values are made non-negative and ordered again after every product (rows negated or swapped with
// them): any matrix of determinant ±1 keeps the gcd and the cofactors' relation.

namespace detail
{
int GcdHalfFrom = 384;           // words: the gcd goes through the half gcd from here (below, Lehmer's passes with
                                 // 62-bit cofactors are as fast; tests move it)
int GcdLeafBits = 64 * 64;       // the recursion's base: Lehmer's passes with the matrix
int JacobiHalfFrom = 384;        // words: the Jacobi symbol through the half gcd from here (tests move it)
int ExtendedGcdHalfFrom = 192;   // the extended gcd likewise (below, the Lehmer passes with the cofactors carried are faster)
}  // namespace detail

namespace detail
{

void GcdMatrix::LeftMultiply(const GcdMatrix& s)
{
    FullInt n00 = s.M00 * M00 + s.M01 * M10, n01 = s.M00 * M01 + s.M01 * M11;
    FullInt n10 = s.M10 * M00 + s.M11 * M10, n11 = s.M10 * M01 + s.M11 * M11;
    M00 = std::move(n00); M01 = std::move(n01); M10 = std::move(n10); M11 = std::move(n11);
}

void GcdMatrix::Apply(FullInt& a, FullInt& b) const
{
    FullInt na = M00 * a + M01 * b, nb = M10 * a + M11 * b;
    a = std::move(na);
    b = std::move(nb);
}

// (a, b) = M·(a, b) when the top parts (a >> k, b >> k) were reduced to (top_a, top_b) by M already:
// M·(a1·2^k + a0, b1·2^k + b0) = (top_a, top_b)·2^k + M·(a0, b0), the products on the low k bits only
void GcdMatrix::ApplyLow(FullInt& a, FullInt& b, const FullInt& top_a, const FullInt& top_b, int64_t k) const
{
    auto low = [k](const FullInt& x)   // x mod 2^k
    {
        if (x.GetBitLength() <= k) return x;
        std::vector<uint64_t> w = x.ToWords(WordOrder::LeastSignificantFirst);
        size_t n = (size_t)((k + 63) / 64);
        w.resize(n);
        if (k % 64) w[n - 1] &= (uint64_t(1) << (k % 64)) - 1;
        return FullInt::FromWords(w, WordOrder::LeastSignificantFirst);
    };
    FullInt a0 = low(a), b0 = low(b);
    FullInt na = (top_a << (int)k) + M00 * a0 + M01 * b0, nb = (top_b << (int)k) + M10 * a0 + M11 * b0;
    a = std::move(na);
    b = std::move(nb);
}

bool GcdMatrix::Normalize(FullInt& a, FullInt& b)
{
    bool changed = false;
    if (a.IsNegative()) { a = -a; M00 = -M00; M01 = -M01; changed = true; }
    if (b.IsNegative()) { b = -b; M10 = -M10; M11 = -M11; changed = true; }
    if (a < b)
    {
        std::swap(a, b);
        std::swap(M00, M10);
        std::swap(M01, M11);
        changed = true;
    }
    return changed;
}

// Along Euclid's remainder sequence (u, v) -> (v, u - q·v) the symbol is followed with one of the
// two odd: D = 0 means the answer is S·(v/u), u odd; D = 1 means S·(u/v), v odd (n odd, so no two
// neighbours are both even). A step, r = u - q·v:
//   D = 1: (u/v) = (r/v), so S·(r/v) with v first: D = 0
//   D = 0, v odd: (v/u) = ±(u/v) = ±(r/v) (- when both are 3 mod 4): D = 0
//   D = 0, v even (r odd): (v/u) = f·(v/r), f = (2/u)(2/r)·ε(w, u)ε(w, r) when v = 2w, w odd
//     (ε(x, y) = - when both are 3 mod 4), f = 1 when 4 divides v (u ≡ r mod v): D = 1
// Everything from u, v, q mod 8 - and the residues of the whole numbers mod 8 follow from the steps
// alone, so the half gcd's recursion on top parts carries the state as it finds the quotients
// (they are the whole numbers' while its margin holds; a normalization that had to act marks the
// state broken, and the caller goes back to its copy).
void JacobiTrack::Step(uint64_t q)
{
    auto two = [](int x) { return (x & 7) == 3 || (x & 7) == 5 ? -1 : 1; };
    int u = U, v = V, r = (u - (int)(q & 7) * v) & 7;
    if (D == 1) D = 0;
    else if (v & 1)
    {
        if ((u & 3) == 3 && (v & 3) == 3) S = -S;
    }
    else
    {
        if ((v & 3) == 2)
        {
            int f = two(u) * two(r);
            if (((v >> 1) & 3) == 3)
            {
                if ((u & 3) == 3) f = -f;
                if ((r & 3) == 3) f = -f;
            }
            S *= f;
        }
        D = 1;
    }
    U = v;
    V = r;
}

void GcdMatrix::Step(const FullInt& q)
{
    FullInt n10 = M00 - q * M10, n11 = M01 - q * M11;
    M00 = std::move(M10); M01 = std::move(M11);
    M10 = std::move(n10); M11 = std::move(n11);
}

}  // namespace detail

namespace
{

using detail::GcdMatrix;
constexpr int Margin = 64;   // bits kept above half by every reduction

int64_t BitLength(const Words& x, int n) { return (n - 1) * int64_t(64) + (64 - std::countl_zero(x[n - 1])); }

// Knuth's algorithm L on the top 62 bits, the cofactors signed
void CofactorsSigned(const Words& u, int nu, const Words& v, int nv, int64_t& sa, int64_t& sb, int64_t& sc, int64_t& sd,
                     detail::JacobiTrack* track = nullptr)
{
    int shift = (nu - 1) * 64 + (64 - std::countl_zero(u[nu - 1])) - 62;
    uint64_t uh = Bits62(u, nu, shift), vh = Bits62(v, nv, shift);
    sa = 1; sb = 0; sc = 0; sd = 1;
    while (true)
    {
        int64_t vc = (int64_t)vh + sc, vd = (int64_t)vh + sd;
        if (vc <= 0 || vd <= 0) break;
        int64_t q = ((int64_t)uh + sa) / vc;
        if (q != ((int64_t)uh + sb) / vd) break;
        int64_t t = sa - q * sc; sa = sc; sc = t;
        t = sb - q * sd; sb = sd; sd = t;
        uint64_t tu = uh - (uint64_t)q * vh; uh = vh; vh = tu;
        if (track) track->Step((uint64_t)q);   // the pass is always applied: its quotients are the steps
    }
}

uint64_t Low3(const FullInt& q) { return q.IsZero() ? 0 : q.Words()[q.Length() - 1] & 7; }

// r0 = p·x + q·y, r1 = c·x + d·y over l words (unsigned; p, q, c, d below 2^62), r0[l], r1[l] the
// carries; the length used returned
int MulAdd2(const Words& x, const Words& y, uint64_t p, uint64_t q, uint64_t c, uint64_t d, int l, Words& r0, Words& r1)
{
    uint64_t k0 = 0, k1 = 0;
    for (int i = 0; i < l; i++)
    {
        uint64_t xi = x[i], yi = y[i], lo, lo2;
        uint64_t h = FullHelper::BigMul(xi, p, &lo), h2 = FullHelper::BigMul(yi, q, &lo2);
        lo += lo2; h += h2 + (lo < lo2 ? 1 : 0);
        lo += k0; h += lo < k0 ? 1 : 0;
        r0[i] = lo; k0 = h;
        h = FullHelper::BigMul(xi, c, &lo);
        h2 = FullHelper::BigMul(yi, d, &lo2);
        lo += lo2; h += h2 + (lo < lo2 ? 1 : 0);
        lo += k1; h += lo < k1 ? 1 : 0;
        r1[i] = lo; k1 = h;
    }
    r0[l] = k0;
    r1[l] = k1;
    return k0 != 0 || k1 != 0 ? l + 1 : l;
}

void Put(Words& w, const FullInt& v)   // w = v, grown when short, zeros above
{
    Words vw = v.ToWords(WordOrder::LeastSignificantFirst);
    if (vw.size() + 1 > w.size()) w.assign(vw.size() + 2, 0);
    else std::fill(w.begin(), w.end(), 0);
    std::copy(vw.begin(), vw.end(), w.begin());
}

// Lehmer's passes until b has at most stop bits (stop 0: to the gcd, Euclid on words at the end; the
// extended gcd's tail), the matrix kept - its columns by the mask columns (1: the first, 2: the
// second; the others left 0) - a >= b. The matrix is a product of
// Euclidean steps, so its entries alternate in sign by a fixed pattern - after k steps the rows are
// ((-1)^k·m00, -(-1)^k·m01) and (-(-1)^k·m10, (-1)^k·m11) - and a step adds magnitudes
// (|c - q·a| = |c| + q·|a|): the entries are kept as magnitudes in words, updated in place, with the
// parity of k
GcdMatrix Leaf(FullInt& a, FullInt& b, int64_t stop, int columns = 3, detail::JacobiTrack* track = nullptr)
{
    Words aw = a.ToWords(WordOrder::LeastSignificantFirst), bw = b.ToWords(WordOrder::LeastSignificantFirst);
    size_t n = aw.size() + 1;
    Words u(n), v(n), t1(n), t2(n);
    std::copy(aw.begin(), aw.end(), u.begin());
    std::copy(bw.begin(), bw.end(), v.begin());
    int nu = Length(u, (int)n), nv = Length(v, (int)n);
    Words m00(n + 1), m01(n + 1), m10(n + 1), m11(n + 1), s0(n + 1), s1(n + 1);
    m00[0] = 1;
    m11[0] = 1;
    int lm = 1;
    bool odd = false;
    auto resizeAll = [&](size_t size)
    {
        for (Words* w : {&m00, &m01, &m10, &m11}) w->resize(size, 0);
        if (s0.size() < size) { s0.assign(size, 0); s1.assign(size, 0); }
    };
    while (BitLength(v, nv) > stop)
    {
        if (nu == 1)
        {
            // one word each: Euclid on words, exact, its steps gathered in word cofactors (magnitudes,
            // below 2^62) and applied to the entries at once
            uint64_t uu = u[0], vv = v[0], ca = 1, cb = 0, cc = 0, cd = 1;
            int steps = 0;
            while (vv != 0 && 64 - std::countl_zero(vv) > stop)
            {
                uint64_t wq = uu / vv;
                if (cc != 0 && (wq >= Limit / cc || wq >= Limit / std::max<uint64_t>(cd, 1))) break;
                uint64_t nc = ca + wq * cc, nd = cb + wq * cd;
                if (nc >= Limit || nd >= Limit) break;
                uint64_t wr = uu - wq * vv;
                ca = cc; cc = nc; cb = cd; cd = nd;
                uu = vv; vv = wr;
                steps++;
                if (track) track->Step(wq);
            }
            if (steps == 0)   // a quotient too large for the word cofactors: the step alone
            {
                uint64_t wq = uu / vv;
                if (track) track->Step(wq);
                ca = 0; cb = 1; cc = 1; cd = wq;
                uint64_t wr = uu - wq * vv;
                uu = vv; vv = wr;
                steps = 1;
            }
            u[0] = uu;
            v[0] = vv;
            if ((size_t)lm + 1 >= m00.size()) resizeAll(lm + 2);
            int w0 = 0, w1 = 0;
            if (columns & 1)
            {
                w0 = MulAdd2(m00, m10, ca, cb, cc, cd, lm, s0, s1);   // (a single step's q < 2^64: no carry lost, p = 0)
                std::swap(m00, s0);
                std::swap(m10, s1);
            }
            if (columns & 2)
            {
                w1 = MulAdd2(m01, m11, ca, cb, cc, cd, lm, s0, s1);
                std::swap(m01, s0);
                std::swap(m11, s1);
            }
            lm = std::max(w0, w1);
            if (steps & 1) odd = !odd;
            continue;
        }
        int64_t sa = 0, sb = 0, sc = 0, sd = 0;
        if (nu - nv < 2) CofactorsSigned(u, nu, v, nv, sa, sb, sc, sd, track);
        if (sb == 0)
        {
            // a large quotient: one division (u, v) = (v, u mod v)
            FullInt r, q = DivRem(FromLsf(u, nu), FromLsf(v, nv), r);
            if (track) track->Step(Low3(q));
            std::swap(u, v);
            nu = nv;
            Words rw = r.ToWords(WordOrder::LeastSignificantFirst);
            std::fill(v.begin(), v.end(), 0);
            std::copy(rw.begin(), rw.end(), v.begin());
            nv = Length(v, (int)rw.size());
            // rows (r0, r1) = (r1, r0 + q·r1) in magnitude, both columns
            FullInt c00 = FromLsf(m10, lm), c01 = FromLsf(m11, lm);
            FullInt n10 = FromLsf(m00, lm) + q * c00, n11 = FromLsf(m01, lm) + q * c01;
            int ln = (int)std::max(n10.ToWords(WordOrder::LeastSignificantFirst).size(), n11.ToWords(WordOrder::LeastSignificantFirst).size());
            Put(m00, c00);
            Put(m01, c01);
            Put(m10, n10);
            Put(m11, n11);
            resizeAll(std::max(std::max(m00.size(), m01.size()), std::max(m10.size(), m11.size())));
            lm = std::max(lm, ln);
            odd = !odd;
            continue;
        }
        // Knuth's algorithm L: the quotients are the whole numbers' ones, so u' = sa·u + sb·v and
        // v' = sc·u + sd·v exactly, both non-negative, the cofactors of each row of opposite signs
        auto mag = [](int64_t x) { return (uint64_t)(x < 0 ? -x : x); };
        Combine(u, v, nu, mag(sa), mag(sb), mag(sc), mag(sd), t1, t2);
        std::swap(u, t1);
        std::swap(v, t2);
        int len = nu + 1;
        nu = Length(u, len);
        nv = Length(v, len);
        if ((size_t)lm + 1 >= m00.size()) resizeAll(lm + 2);
        int l0 = 0, l1 = 0;
        if (columns & 1)
        {
            l0 = MulAdd2(m00, m10, mag(sa), mag(sb), mag(sc), mag(sd), lm, s0, s1);
            std::swap(m00, s0);
            std::swap(m10, s1);
        }
        if (columns & 2)
        {
            l1 = MulAdd2(m01, m11, mag(sa), mag(sb), mag(sc), mag(sd), lm, s0, s1);
            std::swap(m01, s0);
            std::swap(m11, s1);
        }
        lm = std::max(l0, l1);
        if (sb > 0) odd = !odd;   // an odd number of steps (the second cofactor of u's row is + then)
    }
    a = FromLsf(u, nu);
    b = FromLsf(v, nv);
    auto e = [&](const Words& w, bool negative) { FullInt x = FromLsf(w, lm); return negative ? -x : x; };
    GcdMatrix m;
    bool c0 = (columns & 1) != 0, c1 = (columns & 2) != 0;
    m.M00 = c0 ? e(m00, odd) : FullInt();
    m.M01 = c1 ? e(m01, !odd) : FullInt();
    m.M10 = c0 ? e(m10, !odd) : FullInt();
    m.M11 = c1 ? e(m11, odd) : FullInt();
    return m;
}

}  // namespace

namespace detail
{

GcdMatrix GcdLeaf(FullInt& a, FullInt& b, int64_t stop, int columns) { return Leaf(a, b, stop, columns); }

// the reduction above; a >= b >= 0
GcdMatrix GcdReduce(FullInt& a, FullInt& b, JacobiTrack* track, bool matrix)
{
    int64_t n = a.GetBitLength(), half = n / 2;
    if (b.GetBitLength() <= half + Margin) return GcdMatrix();
    if (n < GcdLeafBits) return Leaf(a, b, half + Margin, 3, track);
    // 1. the top half
    FullInt a1 = a >> (int)half, b1 = b >> (int)half;
    GcdMatrix m = GcdReduce(a1, b1, track);
    m.ApplyLow(a, b, a1, b1, half);
    if (m.Normalize(a, b) && track) track->Broken = true;   // a step of the top part was off
    if (b.GetBitLength() <= half + Margin) return m;
    // 2. one division step
    FullInt r, q = DivRem(a, b, r);
    a = std::move(b);
    b = std::move(r);
    m.Step(q);
    if (track) track->Step(Low3(q));
    if (b.GetBitLength() <= half + Margin) return m;
    // 3. the top part that reduces to about half: k + (n2 - k) / 2 = half
    int64_t n2 = a.GetBitLength(), k = std::max<int64_t>(2 * half - n2, 0);
    FullInt a2 = a >> (int)k, b2 = b >> (int)k;
    GcdMatrix s = GcdReduce(a2, b2, track);
    if (k > 0) s.ApplyLow(a, b, a2, b2, k);
    else { a = std::move(a2); b = std::move(b2); }
    if (s.Normalize(a, b) && track) track->Broken = true;
    if (matrix) m.LeftMultiply(s);   // (the callers that drop the matrix spare the product)
    return m;
}

}  // namespace detail

namespace
{

// long a >= b >= 0 brought down to GcdHalfFrom words by the half gcd (the matrices dropped)
void HalfDown(FullInt& a, FullInt& b)
{
    while (!b.IsZero() && b.GetBitLength() > int64_t(64) * GcdHalfFrom)
    {
        int64_t before = a.GetBitLength();
        if (before - b.GetBitLength() <= 128)
        {
            detail::GcdReduce(a, b, nullptr, false);
            if (b.IsZero() || a.GetBitLength() < before) continue;
        }
        // far apart, or no reduction (b already near half of a): one division
        FullInt r = a % b;
        a = std::move(b);
        b = std::move(r);
    }
}

}  // namespace

// The extended gcd below the half gcd: the gcd's Lehmer passes (62-bit cofactors, two halves
// from GcdDoubleFrom words), each applied to the cofactors as well - xu·A ≡ u, xv·A ≡ v (mod B)
// hold through any unimodular step, so a pass need not be an exact Euclidean one (as the half
// gcd's leaf must): u' = ±(a·u - b·v) gives xu' = ±(a·xu - b·xv), the same sign. A large
// quotient: one division. v of one word: one division by it, then Euclid on words, its
// cofactors (m0, m1) with m0·u + m1·v = g combined into x. u >= v > 0; returns g, x its cofactor.
namespace
{
// r = a·x + b·y, or a·x - b·y (sub; negated when negative - the return), over n words of x and y
// (zero above their lengths) and a top word r[n]; a, b < 2^62
bool RowW(const uint64_t* x, const uint64_t* y, int n, uint64_t a, uint64_t b, bool sub, uint64_t* r)
{
    uint64_t ka = 0, kb = 0;
    unsigned char c = 0;
    for (int i = 0; i < n; i++)
    {
        uint64_t la, lb;
        unsigned char k = 0;
        uint64_t ha = FullHelper::BigMul(x[i], a, &la);
        uint64_t s = FullHelper::AddC(la, ka, k); ka = ha + k; k = 0;
        uint64_t hb = FullHelper::BigMul(y[i], b, &lb);
        uint64_t t = FullHelper::AddC(lb, kb, k); kb = hb + k;
        r[i] = sub ? SubB(s, t, c) : FullHelper::AddC(s, t, c);
    }
    r[n] = sub ? SubB(ka, kb, c) : FullHelper::AddC(ka, kb, c);
    if (!sub || (int64_t)r[n] >= 0) return false;
    uint64_t carry = 1;
    for (int i = 0; i <= n; i++)
    {
        uint64_t w = ~r[i] + carry;
        carry = carry == 1 && w == 0 ? 1 : 0;
        r[i] = w;
    }
    return true;
}

// a signed cofactor on words: the magnitude low word first (zero above n), the sign
struct Cof
{
    Words w;
    int n = 1;
    bool neg = false;
    int ext = 1;   // words that may be non-zero (cleared up to it before a longer use)

    void From(const FullInt& v, size_t size)
    {
        Fill(w, size, v, n);
        ext = (int)v.Length();
        neg = v.IsNegative() && !v.IsZero();
    }
    FullInt Value() const
    {
        FullInt m = FullInt::FromWords(std::span<const uint64_t>(w.data(), (size_t)n), WordOrder::LeastSignificantFirst);
        return neg ? -m : m;
    }
};

// r = s·(p·x - q·y) for signed x, y (s = -1 when flip): opposite signs add the magnitudes
void CofRow(const Cof& x, const Cof& y, uint64_t p, uint64_t q, bool flip, Cof& r)
{
    int n = std::max(x.n, y.n);
    if (r.ext > n + 1) std::fill(r.w.begin() + n + 1, r.w.begin() + r.ext, 0);
    bool same = x.neg == y.neg;
    bool turned = RowW(x.w.data(), y.w.data(), n, p, q, same, r.w.data());
    r.ext = n + 1;
    r.n = Length(r.w, n + 1);
    r.neg = (x.neg != turned) != flip;
    if (r.n == 1 && r.w[0] == 0) r.neg = false;
}
}  // namespace

// The extended gcd below the half gcd: the gcd's Lehmer passes (62-bit cofactors, two halves
// from GcdDoubleFrom words), each applied to the cofactors as well - xu·A ≡ u, xv·A ≡ v (mod B)
// hold through any unimodular step, so a pass need not be an exact Euclidean one (as the half
// gcd's leaf must): u' = ±(a·u - b·v) gives xu' = ±(a·xu - b·xv), the same sign - on words, a pass
// over both cofactors (the signs usually opposite: the magnitudes add). A large quotient: one
// division. v of one word: one division by it, then Euclid on words, its cofactors combined into
// x. u >= v > 0; returns g, x its cofactor.
FullInt detail::ExtendedLehmer(const FullInt& U, const FullInt& V, FullInt xu0, FullInt xv0, FullInt& x)
{
    // the buffers: one set a thread, reused (no allocation once long enough)
    thread_local Words u, v, t1, t2;
    thread_local Cof xu, xv, c1, c2;
    int nu, nv;
    size_t n = std::max(U.Length(), V.Length()) + 1;
    Fill(u, n, U, nu);
    Fill(v, n, V, nv);
    t1.assign(n, 0);
    t2.assign(n, 0);
    // the cofactors grow to at most |B| / g: their words now plus u's
    size_t m = std::max(xu0.Length(), xv0.Length()) + (size_t)nu + 3;
    xu.From(xu0, m);
    xv.From(xv0, m);
    c1.w.assign(m, 0);
    c2.w.assign(m, 0);
    c1.ext = c2.ext = (int)m;
    FullInt p, qq, rr;
    while (nv > 1)
    {
        bool stepped = false;
        if (nu - nv < 2)
        {
            uint64_t a, b, c, d;
            if (nu >= GcdDoubleFrom && nu >= 3) Cofactors2x(u, nu, v, nv, a, b, c, d);
            else Cofactors62(u, nu, v, nv, a, b, c, d);
            if (b != 0)
            {
                int neg = Combine(u, v, nu, a, b, c, d, t1, t2);
                int n1 = Length(t1, nu + 1), n2 = Length(t2, nu + 1);
                bool swap = Compare(t1, n1, t2, n2) < 0;
                if (swap ? Compare(t2, n2, u, nu) < 0 : Compare(t1, n1, u, nu) < 0)   // progress
                {
                    CofRow(xu, xv, a, b, (neg & 1) != 0, c1);   // ±(a·xu - b·xv)
                    CofRow(xv, xu, d, c, (neg & 2) != 0, c2);   // ±(d·xv - c·xu)
                    if (swap)
                    {
                        std::swap(t1, t2);
                        std::swap(n1, n2);
                        std::swap(c1, c2);
                    }
                    std::swap(u, t1);
                    std::swap(v, t2);
                    nu = n1;
                    nv = n2;
                    std::swap(xu, c1);
                    std::swap(xv, c2);
                    stepped = true;
                }
            }
        }
        if (!stepped)   // a large quotient: (u, v) = (v, u mod v), xu - q·xv
        {
            DivRem(qq, rr, FromLsf(u, nu), FromLsf(v, nv));
            FullInt nx = xu.Value() - qq * xv.Value();
            std::swap(u, v);
            nu = nv;
            std::swap(xu, xv);
            xv.From(nx, m);
            if (rr.IsZero())
            {
                x = xu.Value();
                return FromLsf(u, nu);
            }
            Words rw = rr.ToWords(WordOrder::LeastSignificantFirst);
            std::fill(v.begin(), v.end(), 0);
            std::copy(rw.begin(), rw.end(), v.begin());
            nv = Length(v, (int)rw.size());
        }
    }
    FullInt fxu = xu.Value(), fxv = xv.Value(), x1, q;
    if (v[0] == 0)
    {
        x = std::move(fxu);
        return FromLsf(u, nu);
    }
    // v one word: r = u mod v, xr = xu - (u / v)·xv; then Euclid on the words (v, r)
    uint64_t dv = v[0], rem = 0;
    if (nu > 1 || u[0] >= dv)
    {
        DivRem(qq, rr, FromLsf(u, nu), FullInt(dv));
        rem = rr.IsZero() ? 0 : rr.Words()[0];
        Multiply(p, qq, fxv);
        Subtract(x1, fxu, p);   // the cofactor of rem
    }
    else
    {
        rem = u[0];   // u < v: one word too (no division)
        x1 = fxu;
    }
    // (dv, rem) with cofactors (xv, x1): Euclid's rows r_k = s_k·dv + t_k·rem; the signs alternate
    // (s_k: + for even k, t_k: + for odd k), so the magnitudes add: |row_(k+1)| = |row_(k-1)| +
    // q·|row_k|, below 2^64. g = r_K: x = s_K·xv + t_K·x1.
    uint64_t r0 = dv, r1w = rem, ms0 = 1, ms1 = 0, mt0 = 0, mt1 = 1;
    int k = 0;
    while (r1w != 0)
    {
        uint64_t qd = r0 / r1w, r2 = r0 - qd * r1w;
        uint64_t ms2 = ms0 + qd * ms1, mt2 = mt0 + qd * mt1;
        r0 = r1w;
        r1w = r2;
        ms0 = ms1; ms1 = ms2;
        mt0 = mt1; mt1 = mt2;
        k++;
    }
    Multiply(p, fxv, ms0);
    if (k & 1) p = -p;
    Multiply(q, x1, mt0);
    if (!(k & 1)) q = -q;
    Add(x, p, q);
    return FullInt(r0);
}

FullInt GreatestCommonDivisor(const FullInt& left, const FullInt& right)
{
    if (left.IsZero()) return Abs(right);
    if (right.IsZero()) return Abs(left);
    if (left.GetBitLength() > int64_t(64) * GcdHalfFrom && right.GetBitLength() > int64_t(64) * GcdHalfFrom)
    {
        // long: the half gcd brings them down, Lehmer's passes finish
        FullInt x = Abs(left), y = Abs(right);
        if (x < y) std::swap(x, y);
        HalfDown(x, y);
        if (y.IsZero()) return x;
        return GreatestCommonDivisor(x, y);
    }
    if (left.Length() == 1 && right.Length() == 1) return FullInt(GcdWords(left.Words()[0], right.Words()[0]));
    // u, v, t1, t2 trade places: one length (a word to spare); the buffers one set a thread, reused
    thread_local Words u, v, t1, t2;
    int nu, nv;
    size_t n = std::max(left.Length(), right.Length()) + 1;
    Fill(u, n, left, nu);
    Fill(v, n, right, nv);
    if (Compare(u, nu, v, nv) < 0)
    {
        std::swap(u, v);
        std::swap(nu, nv);
    }
    t1.assign(n, 0);
    t2.assign(n, 0);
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
