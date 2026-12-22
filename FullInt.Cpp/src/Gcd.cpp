// The greatest common divisor, as FullInt.Core/FullInt.Gcd.cs. One word: binary (shifts and
// subtractions). Longer: Lehmer's algorithm - the Euclidean quotients are found from the top bits
// of both numbers (62 bits; 128 from GcdDoubleFrom words), their product is gathered in four
// cofactors (up to 31 bits; 62), and one pass over the whole numbers applies them (that many bits
// off each number a pass). Any matrix of determinant ±1 keeps the gcd, so a quotient that the top
// bits got wrong costs only progress, never the result: the new numbers are taken as absolute
// values. The numbers are worked in place as little-endian words.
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

}  // namespace

namespace detail   // NumberTheory.cpp
{
int JacobiWords(uint64_t a, uint64_t n);

// s·(x/y): x >= 0, y odd (little-endian words)
int JacobiLehmer(const std::vector<uint64_t>& xw, const std::vector<uint64_t>& yw, int s)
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
            GcdReduce(u, v, &t);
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

int GcdHalfFrom = 1024;          // words: the gcd goes through the half gcd from here (below, Lehmer with 128-bit
                                 // cofactors is as fast; tests move it)
int GcdLeafBits = 64 * 64;       // the recursion's base: Lehmer's passes with the matrix
int JacobiHalfFrom = 64;         // words: the Jacobi symbol through the half gcd from here (tests move it)
int ExtendedGcdHalfFrom = 96;    // the extended gcd likewise (below, its tail - the leaf to the gcd, one column - is faster)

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
GcdMatrix GcdReduce(FullInt& a, FullInt& b, JacobiTrack* track)
{
    int64_t n = a.GetBitLength(), half = n / 2;
    if (b.GetBitLength() <= half + Margin) return GcdMatrix();
    if (n < GcdLeafBits) return Leaf(a, b, half + Margin, 3, track);
    // 1. the top half
    FullInt a1 = a >> (int)half, b1 = b >> (int)half;
    GcdMatrix m = GcdReduce(a1, b1, track);
    m.Apply(a, b);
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
    s.Apply(a, b);
    if (s.Normalize(a, b) && track) track->Broken = true;
    m.LeftMultiply(s);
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
            detail::GcdReduce(a, b);
            if (b.IsZero() || a.GetBitLength() < before) continue;
        }
        // far apart, or no reduction (b already near half of a): one division
        FullInt r = a % b;
        a = std::move(b);
        b = std::move(r);
    }
}

}  // namespace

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
