// The extended gcd and the modular inverse, as FullInt.Core/FullInt.ExtendedGcd.cs: Lehmer's
// algorithm on whole numbers with one cofactor tracked - a pass takes the top 62 bits of u and v
// (aligned on u), runs Knuth's algorithm L on them and applies the 2x2 matrix to (u, v) and
// (xu, xv) at once; a pass whose top bits went wrong (a negative result or no progress) is dropped
// for one division step. y = (g - a·x) / b exactly at the end; x canonical in (-m/2, m/2],
// m = |b| / g. Long numbers first go through the half gcd (Gcd.cpp), its matrices applied to (xu, xv) too.
#include <fullnumerics/FullInt.h>
#include "HalfGcd.h"

#include <cstdint>
#include <stdexcept>
#include <utility>

namespace fullnumerics
{

namespace
{

uint64_t AbsCofactor(int64_t v) { return v < 0 ? static_cast<uint64_t>(-v) : static_cast<uint64_t>(v); }

// r = p·P + q·Q (t1, t2 scratch)
void Combine(FullInt& r, const FullInt& p, int64_t P, const FullInt& q, int64_t Q, FullInt& t1, FullInt& t2)
{
    Multiply(t1, p, AbsCofactor(P));
    Multiply(t2, q, AbsCofactor(Q));
    if (P >= 0 && Q >= 0) Add(r, t1, t2);
    else if (P >= 0) Subtract(r, t1, t2);
    else if (Q >= 0) Subtract(r, t2, t1);
    else
    {
        Add(r, t1, t2);
        r = -r;
    }
}

// bits [s, s + 62) of x (x >= 0)
int64_t Bits62(const FullInt& x, int64_t s)
{
    auto w = x.Words();
    size_t n = w.size();
    size_t k = static_cast<size_t>(s >> 6);
    int b = static_cast<int>(s & 63);
    uint64_t lo = k < n ? w[n - 1 - k] : 0, hi = k + 1 < n ? w[n - 2 - k] : 0;
    uint64_t v = b == 0 ? lo : (lo >> b) | (hi << (64 - b));
    return static_cast<int64_t>(v & ((1ull << 62) - 1));
}

// gcd of words u, v (not both 0) and the cofactor of u: x·u ≡ g (mod v). The Euclidean
// cofactors alternate in sign, so they are kept as magnitudes (at most v / g: a word) and a sign.
uint64_t Words(uint64_t u, uint64_t v, uint64_t* xMag, bool* xNeg)
{
    uint64_t mu = 1, mv = 0;
    bool nu = false, nv = false;
    while (v != 0)
    {
        uint64_t q = u / v, r = u - q * v;
        uint64_t m = mu + q * mv;   // |xu - q·xv|: opposite signs (or one zero)
        bool n = mu != 0 ? nu : !nv;
        u = v;
        v = r;
        mu = mv;
        nu = nv;
        mv = m;
        nv = n;
    }
    *xMag = mu;
    *xNeg = nu && mu != 0;
    return u;
}

// g = gcd(|a|, |b|) and x with x·|a| ≡ g (mod |b|), before the canonical form
FullInt Core(const FullInt& a, const FullInt& b, FullInt& x)
{
    if (a.Length() == 1 && b.Length() == 1)
    {
        uint64_t xm;
        bool xn;
        uint64_t g1 = Words(a.Words()[0], b.Words()[0], &xm, &xn);
        x = FullInt(xm);
        if (xn) x = -x;
        return FullInt(g1);
    }
    FullInt u = Abs(a), v = Abs(b), xu(1), xv(0);
    FullInt nu, nv, nxu, nxv, t1, t2, q, r;
    if (u < v)
    {
        std::swap(u, v);
        std::swap(xu, xv);
    }
    // long: the half gcd brings them down, its matrices applied to the cofactors as well
    while (!v.IsZero() && v.GetBitLength() > int64_t(64) * ExtendedGcdHalfFrom)
    {
        int64_t before = u.GetBitLength();
        if (before - v.GetBitLength() <= 128)
        {
            detail::GcdMatrix m = detail::GcdReduce(u, v);
            m.Apply(xu, xv);
            if (v.IsZero() || u.GetBitLength() < before) continue;
        }
        // far apart, or no reduction (v already near half of u): one division
        DivRem(q, r, u, v);
        Multiply(t1, q, xv);
        Subtract(nxv, xu, t1);
        std::swap(u, v);
        std::swap(v, r);
        std::swap(xu, xv);
        std::swap(xv, nxv);
    }
    while (!v.IsZero())
    {
        int64_t ub = u.GetBitLength(), vb = v.GetBitLength();
        if (ub > 62 && ub - vb < 31)
        {
            int64_t s = ub - 62;
            int64_t uh = Bits62(u, s), vh = Bits62(v, s);
            int64_t A = 1, B = 0, C = 0, D = 1;
            while (vh + C != 0 && vh + D != 0)
            {
                int64_t q1 = (uh + A) / (vh + C), q2 = (uh + B) / (vh + D);
                if (q1 != q2) break;
                int64_t t = A - q1 * C;
                A = C;
                C = t;
                t = B - q1 * D;
                B = D;
                D = t;
                t = uh - q1 * vh;
                uh = vh;
                vh = t;
            }
            if (B != 0)
            {
                Combine(nu, u, A, v, B, t1, t2);
                Combine(nv, u, C, v, D, t1, t2);
                // a valid pass: both non-negative and u smaller (else the top bits went wrong)
                if (!nu.IsNegative() && !nv.IsNegative() && nu < u)
                {
                    Combine(nxu, xu, A, xv, B, t1, t2);
                    Combine(nxv, xu, C, xv, D, t1, t2);
                    std::swap(u, nu);
                    std::swap(v, nv);
                    std::swap(xu, nxu);
                    std::swap(xv, nxv);
                    if (u < v)
                    {
                        std::swap(u, v);
                        std::swap(xu, xv);
                    }
                    continue;
                }
            }
        }
        // one division step: (u, v) = (v, u mod v), (xu, xv) = (xv, xu - q·xv)
        DivRem(q, r, u, v);
        Multiply(t1, q, xv);
        Subtract(nxv, xu, t1);
        std::swap(u, v);
        std::swap(v, r);   // u = old v, v = old u mod v
        std::swap(xu, xv);
        std::swap(xv, nxv);   // xu = old xv, xv = old xu - q·old xv
    }
    x = std::move(xu);
    return u;
}

// the inverse of value modulo |modulus| in [0, |modulus|); false when there is none
bool Inverse(const FullInt& value, const FullInt& modulus, FullInt& result)
{
    FullInt m = Abs(modulus);
    if (m.IsOne())
    {
        result = FullInt(0);
        return true;
    }
    FullInt v = value % m;
    if (v.IsNegative()) v += m;
    if (v.IsZero()) return false;
    FullInt x, g = Core(v, m, x);
    if (!g.IsOne()) return false;
    x %= m;
    if (x.IsNegative()) x += m;
    result = std::move(x);
    return true;
}

}  // namespace

FullInt ExtendedGcd(const FullInt& left, const FullInt& right, FullInt& x, FullInt& y)
{
    if (right.IsZero())
    {
        x = FullInt(left.IsZero() ? 0 : left.IsNegative() ? -1 : 1);
        y = FullInt(0);
        return Abs(left);
    }
    FullInt cx, g = Core(left, right, cx);
    if (left.IsNegative()) cx = -cx;
    FullInt m = Abs(right) / g;
    cx %= m;
    if (cx.IsNegative()) cx += m;
    if ((cx << 1) > m) cx -= m;
    y = (g - left * cx) / right;   // exact
    x = std::move(cx);
    return g;
}

FullInt ModInverse(const FullInt& value, const FullInt& modulus)
{
    if (modulus.IsZero()) throw std::domain_error("division by zero");
    FullInt r;
    if (!Inverse(value, modulus, r)) throw std::domain_error("FullInt: value has no inverse modulo modulus");
    return r;
}

bool TryModInverse(const FullInt& value, const FullInt& modulus, FullInt& result)
{
    if (modulus.IsZero()) throw std::domain_error("division by zero");
    return Inverse(value, modulus, result);
}

}  // namespace fullnumerics
