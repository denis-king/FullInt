// The extended gcd and the modular inverse, as FullInt.Core/FullInt.ExtendedGcd.cs. Long numbers go
// through the half gcd (Gcd.cpp), its matrices applied to the cofactor pair (xu, xv) as well; the
// tail is the half gcd's leaf run to the gcd - Lehmer's passes on words, Euclid on words at the end,
// the column of the matrix x needs kept as magnitudes - and x from it. One word: Euclid on words.
// y = (g - a·x) / b exactly at the end; x canonical in (-m/2, m/2], m = |b| / g.
#include <fullnumerics/FullInt.h>
#include "HalfGcd.h"

#include <cstdint>
#include <stdexcept>
#include <utility>

namespace fullnumerics
{

namespace
{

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
    FullInt nxv, t1, q, r;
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
    if (!v.IsZero())
    {
        // the tail: the half gcd's leaf to the end - Lehmer's passes on words with the matrix kept
        // as magnitudes - then x from its first row
        detail::GcdMatrix m = detail::GcdLeaf(u, v, 0, (xu.IsZero() ? 0 : 1) | (xv.IsZero() ? 0 : 2));   // only the columns x needs
        xu = m.M00 * xu + m.M01 * xv;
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
        // x and y may be the same objects as left or right: read everything before writing
        FullInt g = Abs(left);
        int sign = left.Sign();
        x = FullInt(sign);
        y = FullInt(0);
        return g;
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
