// Port of FullInt.Core/Toom3.cs.
//
// Toom-3 (Toom-Cook 3-way), evaluation points 0, 1, -1, -2, inf; Bodrato's interpolation:
//   a = a2·X² + a1·X + a0,  b likewise,  X = B^k  (a0, a1: k words, a2: the rest)
//   r(t) = a(t)·b(t) at t = 0, 1, -1, -2, inf  (five products of about k words)
//   r3 = (r(-2) - r(1)) / 3,  r1 = (r(1) - r(-1)) / 2,  r2 = r(-1) - r(0)
//   r3 = (r2 - r3) / 2 + 2·r(inf),  r2 = r2 + r1 - r(inf),  r1 = r1 - r3
//   a·b = r(0) + r1·X + r2·X² + r3·X³ + r(inf)·X⁴
// Values at -1 and -2 and the interpolation temporaries are signed (sign-magnitude: a span
// plus a bool); the final r1, r2, r3 are never negative. Needs lb > 2k (checked by the caller).
#include <fullnumerics/Karatsuba.h>

#include <cstring>
#include <stdexcept>

namespace fullnumerics {

#if FULLINT_X64
namespace {

// x64 Toom-3 on the kernels directly (Toom3X below). Words big-endian: a value's low part is
// its end. r[0, n) = x[0, n) + y[0, m) (y at the low end, m <= n); returns the carry. r may be x.
uint64_t AddShort(const uint64_t* x, size_t n, const uint64_t* y, size_t m, uint64_t* r)
{
    uint64_t c = m ? Fullint64AddNWIN(x + (n - m), y, r + (n - m), (int64_t)m) : 0;
    size_t i = n - m;
    if (x == r)
        while (c && i-- > 0) c = ++r[i] == 0;
    else
        while (i-- > 0) { uint64_t v = x[i] + c; c = v < c; r[i] = v; }
    return c;
}

// r[0, n) = x[0, n) - y[0, m); returns the borrow. r may be x.
uint64_t SubShort(const uint64_t* x, size_t n, const uint64_t* y, size_t m, uint64_t* r)
{
    uint64_t c = m ? Fullint64SubNWIN(x + (n - m), y, r + (n - m), (int64_t)m) : 0;
    size_t i = n - m;
    if (x == r)
        while (c && i-- > 0) c = r[i]-- == 0;
    else
        while (i-- > 0) { uint64_t v = x[i]; r[i] = v - c; c = v < c; }
    return c;
}

int Cmp(const uint64_t* x, const uint64_t* y, size_t n)
{
    for (size_t i = 0; i < n; i++)
        if (x[i] != y[i]) return x[i] > y[i] ? 1 : -1;
    return 0;
}

// the values at 1, -1, 2 of x2·X² + x1·X + x0 (x0, x1: k words, x2: s words), e = k + 1 words
// each: p1 = x0 + x1 + x2, pm1 = |x0 - x1 + x2| (returns true when x0 - x1 + x2 < 0),
// p2 = 2·(p1 + x2) - x0 = x0 + 2·x1 + 4·x2 (< 7X)
bool Eval3(const uint64_t* x2, size_t s, const uint64_t* x1, const uint64_t* x0, size_t k, uint64_t* p1, uint64_t* pm1, uint64_t* p2)
{
    uint64_t* t = pm1;                                            // x0 + x2 first, in pm1's place
    t[0] = AddShort(x0, k, x2, s, t + 1);
    p1[0] = t[0] + Fullint64AddNWIN(t + 1, x1, p1 + 1, (int64_t)k);
    p2[0] = p1[0] + AddShort(p1 + 1, k, x2, s, p2 + 1);
    Fullint64AddNWIN(p2, p2, p2, (int64_t)(k + 1));
    SubShort(p2, k + 1, x0, k, p2);
    bool neg = t[0] == 0 && Cmp(t + 1, x1, k) < 0;
    if (neg)
    {
        Fullint64SubNWIN(x1, t + 1, pm1 + 1, (int64_t)k);
        pm1[0] = 0;
    }
    else
        pm1[0] = t[0] - Fullint64SubNWIN(t + 1, x1, pm1 + 1, (int64_t)k);
    return neg;
}

void Shr1(uint64_t* x, size_t n) { FullIntCore::ShiftRight(CSpan(x, n), 1, Span(x, n)); }

}  // namespace
#endif

void Karatsuba::Toom3(CSpan a, CSpan b, Span r, Span scratch, const Limits& lim)
{
#if FULLINT_X64
    if (KernelChoice::MulAdx())
    {
        Toom3X(a, b, r, scratch, lim);
        return;
    }
#endif
    size_t la = a.size(), lb = b.size(), len = la + lb;
    size_t k = (la + 2) / 3;
    CSpan a0 = a.subspan(la - k), a1 = a.subspan(la - 2 * k, k), a2 = a.subspan(0, la - 2 * k);
    CSpan b0 = b.subspan(lb - k), b1 = b.subspan(lb - 2 * k, k), b2 = b.subspan(0, lb - 2 * k);

    size_t e = k + 1;          // words of a value at 1, -1, -2 (|p(-2)| < 5·X, |p(1)| < 3·X)
    size_t l = 2 * e;          // words of their products and of every interpolation value (< 34·X²)
    Span p1 = scratch.subspan(0, e), pm1 = scratch.subspan(e, e), pm2 = scratch.subspan(2 * e, e);
    Span q1 = scratch.subspan(3 * e, e), qm1 = scratch.subspan(4 * e, e), qm2 = scratch.subspan(5 * e, e);
    size_t o = 6 * e;
    Span r1 = scratch.subspan(o, l), rm1 = scratch.subspan(o + l, l), rm2 = scratch.subspan(o + 2 * l, l);
    Span t = scratch.subspan(o + 3 * l, l), u = scratch.subspan(o + 4 * l, l);
    Span rest = scratch.subspan(o + 5 * l);

    bool nPm1, nPm2, nQm1, nQm2;
    Evaluate(a0, a1, a2, p1, pm1, pm2, nPm1, nPm2);
    if (Same(a, b)) { q1 = p1; qm1 = pm1; qm2 = pm2; nQm1 = nPm1; nQm2 = nPm2; }   // a square: one evaluation
    else Evaluate(b0, b1, b2, q1, qm1, qm2, nQm1, nQm2);

    Mul(p1, q1, r1, rest, lim);
    Mul(pm1, qm1, rm1, rest, lim);
    Mul(pm2, qm2, rm2, rest, lim);
    bool nRm1 = nPm1 != nQm1, nRm2 = nPm2 != nQm2;

    // r(0) and r(inf) go straight into their final places in r; the 2k words between them are cleared
    Span r0 = r.subspan(len - 2 * k);
    Span rInf = r.subspan(0, len - 4 * k);
    Mul(a0, b0, r0, rest, lim);
    Mul(a2, b2, rInf, rest, lim);
    std::memset(r.data() + (len - 4 * k), 0, 2 * k * sizeof(uint64_t));

    // r3 = (r(-2) - r(1)) / 3                      -> u
    bool n3 = SignedAdd(rm2, nRm2, r1, true, t);
    FullIntCore::DivExact(t, 3, u);                 // exact
    // r1 = (r(1) - r(-1)) / 2                      -> r1
    bool n1 = SignedAdd(r1, false, rm1, !nRm1, r1);
    FullIntCore::ShiftRight(r1, 1, r1);             // exact
    // r2 = r(-1) - r(0)                            -> rm1
    bool n2 = SignedAdd(rm1, nRm1, r0, true, rm1);
    // r3 = (r2 - r3) / 2 + 2·r(inf)                -> t
    n3 = SignedAdd(rm1, n2, u, !n3, t);
    FullIntCore::ShiftRight(t, 1, t);               // exact
    n3 = SignedAdd(t, n3, rInf, false, t);
    n3 = SignedAdd(t, n3, rInf, false, t);
    // r2 = r2 + r1 - r(inf)                        -> rm1
    n2 = SignedAdd(rm1, n2, r1, n1, rm1);
    n2 = SignedAdd(rm1, n2, rInf, true, rm1);
    // r1 = r1 - r3                                 -> r1
    n1 = SignedAdd(r1, n1, t, !n3, r1);

    if (n1 || n2 || n3)
    {
        throw std::logic_error("Toom3: negative interpolation result (internal error)");
    }

    // r += r1·X + r2·X² + r3·X³  (in place, from the low end; everything fits len words)
    AddAt(r, r1, len - k);
    AddAt(r, rm1, len - 2 * k);
    AddAt(r, t, len - 3 * k);
}

#if FULLINT_X64
// x64 with BMI2 + ADX: Toom-3 on the points 0, 1, -1, 2, inf (no sign at 2) and the kernels
// directly - equal-length passes (AddN / SubN), the short operands' carries by hand, the
// division by 3 by DivExactM (~2.1 cycles a word against the Hensel kernel's 7-9 on Zen 3).
// Interpolation (Bodrato), v_t = r(t), c_i the coefficients:
//   T1 = (v2 - vm1) / 3,  T2 = (v1 - vm1) / 2,  T3 = vm1 - v0,  T1 = (T1 - T3) / 2
//   c2 = T3 + T2 - vinf,  T1 = T1 - 2·vinf,  c3 = T1 - T2,  c1 = T2 - c3
void Karatsuba::Toom3X(CSpan a, CSpan b, Span r, Span scratch, const Limits& lim)
{
    size_t la = a.size(), lb = b.size(), len = la + lb;
    size_t k = (la + 2) / 3, sa = la - 2 * k, sb = lb - 2 * k;
    size_t e = k + 1, l = 2 * e, lv = len - 4 * k;
    uint64_t *p1 = scratch.data(), *pm1 = p1 + e, *p2 = pm1 + e, *q1 = p2 + e, *qm1 = q1 + e, *q2 = qm1 + e;
    uint64_t *v1 = q2 + e, *vm1 = v1 + l, *v2 = vm1 + l;
    Span rest = scratch.subspan(6 * e + 3 * l);
    const uint64_t* A = a.data();
    const uint64_t* B = b.data();

    bool square = Same(a, b);
    bool na = Eval3(A, sa, A + sa, A + sa + k, k, p1, pm1, p2), nb = na;
    if (square) { q1 = p1; qm1 = pm1; q2 = p2; }
    else nb = Eval3(B, sb, B + sb, B + sb + k, k, q1, qm1, q2);
    bool sm = na != nb;                                                 // vm1 < 0

    Mul(CSpan(p1, e), CSpan(q1, e), Span(v1, l), rest, lim);
    Mul(CSpan(pm1, e), CSpan(qm1, e), Span(vm1, l), rest, lim);
    Mul(CSpan(p2, e), CSpan(q2, e), Span(v2, l), rest, lim);
    uint64_t* v0 = r.data() + len - 2 * k;                              // r(0) and r(inf) in place
    uint64_t* vinf = r.data();
    Mul(a.subspan(la - k), b.subspan(lb - k), Span(v0, 2 * k), rest, lim);
    Mul(a.subspan(0, sa), b.subspan(0, sb), Span(vinf, lv), rest, lim);

    auto addN = [&](const uint64_t* x, const uint64_t* y, uint64_t* z) { Fullint64AddNWIN(x, y, z, (int64_t)l); };
    auto subN = [&](const uint64_t* x, const uint64_t* y, uint64_t* z) { Fullint64SubNWIN(x, y, z, (int64_t)l); };
    // T1 = (v2 - vm1) / 3                                   -> v2
    (sm ? Fullint64AddNWIN : Fullint64SubNWIN)(v2, vm1, v2, (int64_t)l);
    Fullint64DivExactMWIN_adx(v2, v2, (int64_t)l, ~0ull / 3);
    // T2 = (v1 - vm1) / 2                                   -> v1
    (sm ? Fullint64AddNWIN : Fullint64SubNWIN)(v1, vm1, v1, (int64_t)l);
    Shr1(v1, l);
    // T3 = vm1 - v0 (signed)                                -> vm1
    bool n3;
    if (sm)
    {
        AddShort(vm1, l, v0, 2 * k, vm1);
        n3 = true;
    }
    else
    {
        size_t top = l - 2 * k;
        bool ge = false;
        for (size_t i = 0; i < top; i++) if (vm1[i]) { ge = true; break; }
        if (!ge) ge = Cmp(vm1 + top, v0, 2 * k) >= 0;
        if (ge)
        {
            SubShort(vm1, l, v0, 2 * k, vm1);
            n3 = false;
        }
        else
        {
            Fullint64SubNWIN(v0, vm1 + top, vm1 + top, (int64_t)(2 * k));   // (vm1's top words are 0)
            n3 = true;
        }
    }
    // T1 = (T1 - T3) / 2                                    -> v2
    (n3 ? Fullint64AddNWIN : Fullint64SubNWIN)(v2, vm1, v2, (int64_t)l);
    Shr1(v2, l);
    // c2 = T3 + T2 - vinf                                   -> vm1
    if (n3) subN(v1, vm1, vm1);
    else addN(vm1, v1, vm1);
    SubShort(vm1, l, vinf, lv, vm1);
    // T1 = T1 - 2·vinf; c3 = T1 - T2                        -> v2
    SubShort(v2, l, vinf, lv, v2);
    SubShort(v2, l, vinf, lv, v2);
    subN(v2, v1, v2);
    // c1 = T2 - c3                                          -> v1
    subN(v1, v2, v1);

    // r += c1·X + c2·X² + c3·X³ (r(0) and r(inf) in place, the 2k words between them cleared)
    std::memset(r.data() + lv, 0, 2 * k * sizeof(uint64_t));
    AddAt(r, CSpan(v1, l), len - k);
    AddAt(r, CSpan(vm1, l), len - 2 * k);
    AddAt(r, CSpan(v2, l), len - 3 * k);
}
#endif

// p(1) = x0 + x1 + x2,  p(-1) = x0 - x1 + x2,  p(-2) = (p(-1) + x2)·2 - x0  (all e = k + 1 words)
void Karatsuba::Evaluate(CSpan x0, CSpan x1, CSpan x2, Span p1, Span pm1, Span pm2, bool& negPm1, bool& negPm2)
{
    FullIntCore::Add(x0, x2, pm2);                       // pm2 = x0 + x2 (temporary)
    FullIntCore::Add(pm2, x1, p1);                       // p(1)
    negPm1 = FullIntCore::Sub(pm2, x1, pm1) < 0;         // p(-1), |x0 + x2 - x1|
    bool n = SignedAdd(pm1, negPm1, x2, false, pm2);     // p(-1) + x2
    FullIntCore::Add(pm2, pm2, pm2);                     // ·2
    negPm2 = SignedAdd(pm2, n, x0, true, pm2);           // - x0
}

// r = (±x) + (±y) in sign-magnitude; returns the sign of r (true = negative).
// r may alias x or y; all values fit r (the add's carry out is always zero here).
bool Karatsuba::SignedAdd(CSpan x, bool xNegative, CSpan y, bool yNegative, Span r)
{
    if (xNegative == yNegative)
    {
        FullIntCore::Add(x, y, r);
        return xNegative;
    }
    int c = FullIntCore::Sub(x, y, r);   // |x - y|, c = sign of (|x| - |y|)
    return c > 0 ? xNegative : c < 0 ? yNegative : false;
}

}  // namespace fullnumerics
