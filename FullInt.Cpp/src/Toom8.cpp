// Toom-8 (Toom-Cook 8-way): 15 products of about k words instead of Toom-6's 11 of k·4/3.
//   a = a7·X⁷ + ... + a0,  b likewise,  X = B^k  (a0..a6: k words, a7: the rest)
//   r(t) = a(t)·b(t) = c14·t¹⁴ + ... + c0 at t = 0, inf, ±1, ±2, ±4, ±8, ±1/2, ±1/4, 1/8:
//   W(±s) for s = 1, 2, 4, 8; Wh(±) = 2^14·r(±1/2), Wq(±) = 2^28·r(±1/4), Wo = 2^42·r(1/8)
// Every c is >= 0. With S = s², the pairs split into even and odd parts:
//   E_s = (W(s) + W(-s))/2 = sum c_2j·S^j,   O_s = (W(s) - W(-s))/(2s) = sum c_2j+1·S^j
//   Eh = sum c_2j·4^(7-j),  Oh = (Wh - Wmh)/4 = sum c_2j+1·4^(6-j);  Eq, Oq likewise with 16
// Even: c0, c14 known; e_i = c_2i (i = 1..6), A(S) = sum e_i·S^(i-1) = (E_s - c0 - c14·S^7)/S
// at S = 1, 4, 16, 64 and the reversed R(S) = sum e_i·S^(6-i) at 4, 16 (from 1/2, 1/4):
//   p_i = e_i + e_7-i, q_i = e_7-i - e_i (i = 1..3); P = A + R, Q = A - R (signed):
//   P(S) = p1(1 + S^5) + p2(S + S^4) + p3(S² + S³),  Q(S) = q1(S^5 - 1) + q2(S^4 - S) + q3(S³ - S²)
//   T1 = (P4 - 80·A1)/45 = 21p1 + 4p2,  T2 = (P16 - 4352·A1)/3825 = 273p1 + 16p2,
//   p1 = (T2 - 4·T1)/189,  p2 = (T1 - 21·p1)/4,  p3 = A1 - p1 - p2
//   Q64 = 2·A64 - P(64) (P(64) from the p's by shifts);  U1 = (Q16 - 80·Q4)/2835 = 341q1 + 16q2,
//   q1 = (Q64 - 5376·Q4 - 963900·U1)/739552275,  q2 = (U1 - 341·q1)/16,
//   q3 = (Q4 - 1023·q1 - 252·q2)/48;  e_i = (p_i - q_i)/2, e_7-i = (p_i + q_i)/2
// Odd: d_j = c_2j+1 (j = 0..6), O(S) = sum d_j·S^j at S = 1, 4, 16, 64, R(S) = sum d_j·S^(6-j)
// at 4, 16 and at 64: (Wo - sum c_2j·2^(42-6j))/8. Z = O + R, V = O - R (signed);
// u_j = d_j + d_6-j, x_j = d_6-j - d_j (j = 0..2), w = d3:
//   K(S) = Z(S) - 2S³·O1 = u0(S³ - 1)² + u1·S(S² - 1)² + u2·S²(S - 1)²   (K1, K2, K3 at 4, 16, 64)
//   Y1 = (K2 - 400·K1)/42525 = 357u0 + 16u1,  Y2 = (K3 - 112896·K1)/15181425 = 4497u0 + 64u1,
//   u0 = (Y2 - 4·Y1)/3069,  u1 = (Y1 - 357·u0)/16,
//   u2 = (K1 - 3969·u0 - 900·u1)/144,  w = O1 - u0 - u1 - u2
//   V(S) = x0(S^6 - 1) + x1(S^5 - S) + x2(S^4 - S²)
//   Y1x = (V16 - 272·V4)/48195 = 325x0 + 16x1,  Y2x = (V64 - 69888·V4)/15663375 = 4369x0 + 64x1,
//   x0 = (Y2x - 4·Y1x)/3069,  x1 = (Y1x - 325·x0)/16,
//   x2 = (V4 - 4095·x0 - 1020·x1)/240;  d_j = (u_j - x_j)/2, d_6-j = (u_j + x_j)/2
// Every division is exact; values that must be >= 0 are checked. T1 / T2, U1 / Y1, p1 / Y1x,
// Y2 / Y2x, u0 / x0: independent pairs (one pass each on AArch64). Needs lb > 7k (checked by the
// caller).
#include <fullnumerics/Karatsuba.h>

#include <cstring>
#include <stdexcept>

namespace fullnumerics {

namespace {

// r = x·c (x: l words with a zero top word, r: l words, r != x; c < 2^32)
void MulSmall(CSpan x, uint64_t c, Span r)
{
#if FULLINT_TOOM_FUSED
    Fullint64MulSmallWIN(x.data(), r.data(), (int64_t)x.size(), c);
#else
    uint64_t one[1] = { c };
    FullIntCore::Mult(x.subspan(1), CSpan(one, 1), r);
#endif
}

// q = x / d, the division known to be exact
void DivExact(CSpan x, uint64_t d, Span q)
{
    if (FullIntCore::DivExact(x, d, q) != 0) throw std::logic_error("Toom8: inexact division (internal error)");
}

#if !FULLINT_TOOM_FUSED
// t = b << s in t.size() words, aligned at the low end (s = 1..63; the value fits)
void Lsh(CSpan b, int s, Span t)
{
    size_t n = t.size(), m = b.size();
    uint64_t carry = 0;
    for (size_t j = 0; j < n; j++)
    {
        uint64_t w = j < m ? b[m - 1 - j] : 0;
        t[n - 1 - j] = (w << s) | carry;
        carry = w >> (64 - s);
    }
}
#endif

// r = x + y for the signed values (x, xNegative), (y, yNegative); returns the sign
bool SAdd(CSpan x, bool xNegative, CSpan y, bool yNegative, Span r)
{
    if (xNegative == yNegative)
    {
        FullIntCore::Add(x, y, r);
        return xNegative;
    }
    int c = FullIntCore::Sub(x, y, r);
    return c > 0 ? xNegative : c < 0 ? yNegative : false;
}

// a += b << s (s = 1..63; the sum fits a); tmp: a.size() words
void AddLsh(Span a, CSpan b, int s, Span tmp)
{
#if FULLINT_TOOM_FUSED
    (void)tmp;
    ToomAddLsh(a, b, a, s);
#else
    Span t = tmp.subspan(0, a.size());
    Lsh(b, s, t);
    FullIntCore::Add(a, t, a);
#endif
}

// a -= b << s (s = 1..63); true when it went negative
bool SubLsh(Span a, CSpan b, int s, Span tmp)
{
#if FULLINT_TOOM_FUSED
    (void)tmp;
    return ToomSubLsh(a, b, s);
#else
    Span t = tmp.subspan(0, a.size());
    Lsh(b, s, t);
    return FullIntCore::Sub(a, t, a) < 0;
#endif
}

// minus = (w - m) >> sm, plus = (w + m) >> sp (m given as |m| and its sign); minus not w or
// m, plus may be either; true when the difference went negative
bool Halves(CSpan w, CSpan m, bool mNegative, Span minus, int sm, Span plus, int sp)
{
#if FULLINT_TOOM_FUSED
    return ToomHalves(w, m, mNegative, minus, sm, plus, sp);
#else
    bool neg;
    if (mNegative)
    {
        FullIntCore::Add(w, m, minus);
        neg = FullIntCore::Sub(w, m, plus) < 0;
    }
    else
    {
        neg = FullIntCore::Sub(w, m, minus) < 0;
        FullIntCore::Add(w, m, plus);
    }
    FullIntCore::ShiftRight(minus, sm, minus);
    FullIntCore::ShiftRight(plus, sp, plus);
    return neg;
#endif
}

// plus = even + odd, minus = |even - odd|; returns true when even - odd < 0
bool Pair(CSpan even, CSpan odd, Span plus, Span minus)
{
    FullIntCore::Add(even, odd, plus);
    return FullIntCore::Sub(even, odd, minus) < 0;
}

// t = x0 + (x1 << s) + (x2 << 2s) + (x3 << 3s) (t: e words, x0..x3 at most e - 1 words, s = 0..21)
void Sum4(Span t, CSpan x0, CSpan x1, CSpan x2, CSpan x3, int s, Span tmp)
{
    if (s == 0)
    {
        FullIntCore::Add(x0, x1, t);
        FullIntCore::Add(t, x2, t);
        FullIntCore::Add(t, x3, t);
        return;
    }
#if FULLINT_TOOM_FUSED
    (void)tmp;
    t[0] = ToomAddLsh(x0, x1, t.subspan(1), s);   // x1: e - 1 words
    ToomAddLsh(t, x2, t, 2 * s);
    ToomAddLsh(t, x3, t, 3 * s);
#else
    std::memset(t.data(), 0, t.size() * sizeof(uint64_t));
    std::memcpy(t.data() + t.size() - x0.size(), x0.data(), x0.size() * sizeof(uint64_t));
    AddLsh(t, x1, s, tmp);
    AddLsh(t, x2, 2 * s, tmp);
    AddLsh(t, x3, 3 * s, tmp);
#endif
}

// t <<= s (t: e words, the value fits)
void ShiftIn(Span t, int s, Span tmp)
{
#if FULLINT_TOOM_FUSED
    (void)tmp;
    ToomAddLsh(CSpan(), t, t, s);
#else
    Span u = tmp.subspan(0, t.size());
    Lsh(t, s, u);
    std::memcpy(t.data(), u.data(), t.size() * sizeof(uint64_t));
#endif
}

// q1 = x1 / d1 and q2 = x2 / d2 (both exact, the same length); AArch64: in one pass, two
// independent chains interleaved
void DivExact2(CSpan x1, uint64_t d1, Span q1, CSpan x2, uint64_t d2, Span q2)
{
#if FULLINT_TOOM_FUSED
    if (Fullint64DivExact2WIN(x1.data(), q1.data(), x2.data(), q2.data(), (int64_t)x1.size(), d1, d2) != 0)
        throw std::logic_error("Toom8: inexact division (internal error)");
#else
    DivExact(x1, d1, q1);
    DivExact(x2, d2, q2);
#endif
}

// acc = acc + c·x for the signed values (acc, accNegative) and (x, xNegative); returns the sign
bool Acc(Span acc, bool accNegative, CSpan x, bool xNegative, uint64_t c, Span tmp)
{
    if (c == 1) return SAdd(acc, accNegative, x, xNegative, acc);
    MulSmall(x, c, tmp);
    return SAdd(acc, accNegative, tmp, xNegative, acc);
}

#if FULLINT_TOOM_FUSED
// plus = a + (b << s), minus = |a - (b << s)| (n words each, b << s fitting); returns the sign of
// a - (b << s): -1, 0, 1. s = 0: a plain pair.
int PairLsh(CSpan a, CSpan b, int s, Span plus, Span minus)
{
    size_t n = a.size();
    if (s == 0)
    {
        FullIntCore::Add(a, b, plus);
        int c = FullIntCore::Sub(a, b, minus);
        return c;
    }
    // compare from the top: word j of b << s is b[j] << s | b[j + 1] >> (64 - s)
    int c = 0;
    for (size_t j = 0; j < n; j++)
    {
        uint64_t w = (b[j] << s) | (j + 1 < n ? b[j + 1] >> (64 - s) : 0);
        if (a[j] != w) { c = a[j] > w ? 1 : -1; break; }
    }
    (c >= 0 ? Fullint64AddSubLshWIN : Fullint64AddRSubLshWIN)(a.data(), b.data(), plus.data(), minus.data(), (int64_t)n, s);
    return c;
}
#endif

}  // namespace

// the thirteen values of x7·X⁷ + ... + x0 (e words each, into v at i·e): p(1), p(-1), p(2),
// p(-2), p(4), p(-4), p(8), p(-8), 2^7·p(±1/2), 4^7·p(±1/4), 8^7·p(1/8). Returns the signs of
// the six negative points as bits 0..5. tmp: 3e words.
int Karatsuba::Evaluate8(const CSpan* x, Span v, size_t e, Span tmp)
{
    Span t = tmp.subspan(0, e), u = tmp.subspan(e, e), s = tmp.subspan(2 * e, e);
    int signs = 0;
#if FULLINT_TOOM_FUSED
    // every sum of four in one pass (Sum4Lsh), the odd part's factor s in the pair's pass:
    // even ± (odd << i); x7 zero-padded to k words in s
    size_t k = e - 1;
    CSpan y[8];
    for (int j = 0; j < 7; j++) y[j] = x[j];
    std::memset(s.data(), 0, (k - x[7].size()) * sizeof(uint64_t));
    std::memcpy(s.data() + (k - x[7].size()), x[7].data(), x[7].size() * sizeof(uint64_t));
    y[7] = s.subspan(0, k);
    auto sum4 = [&](Span r, int j0, int j1, int j2, int j3, int sh) {
        r[0] = Fullint64Sum4LshWIN(y[j0].data(), y[j1].data(), y[j2].data(), y[j3].data(), r.data() + 1,
                                   (int64_t)k, sh, (2 * sh) | (3 * sh) << 8);
    };
    for (int i = 0; i < 4; i++)
    {
        sum4(t, 0, 2, 4, 6, 2 * i);
        sum4(u, 1, 3, 5, 7, 2 * i);
        signs |= PairLsh(t, u, i, v.subspan(2 * i * e, e), v.subspan((2 * i + 1) * e, e)) < 0 ? 1 << i : 0;
    }
    for (int i = 1; i <= 2; i++)
    {
        sum4(t, 6, 4, 2, 0, 2 * i);
        sum4(u, 7, 5, 3, 1, 2 * i);
        signs |= PairLsh(u, t, i, v.subspan((6 + 2 * i) * e, e), v.subspan((7 + 2 * i) * e, e)) > 0 ? 1 << (3 + i) : 0;
    }
    sum4(t, 7, 5, 3, 1, 6);
    sum4(u, 6, 4, 2, 0, 6);
    ToomAddLsh(t, u, v.subspan(12 * e, e), 3);
#else
    // s = 1, 2, 4, 8: even x0 + x2·S + x4·S² + x6·S³, odd s·(x1 + x3·S + x5·S² + x7·S³), S = s²
    for (int i = 0; i < 4; i++)
    {
        Sum4(t, x[0], x[2], x[4], x[6], 2 * i, s);
        Sum4(u, x[1], x[3], x[5], x[7], 2 * i, s);
        if (i > 0) ShiftIn(u, i, s);
        signs |= Pair(t, u, v.subspan(2 * i * e, e), v.subspan((2 * i + 1) * e, e)) ? 1 << i : 0;
    }
    // 1/2, 1/4 (times 2^7, 4^7): even 2^(1, 2)·(x6 + x4·S + x2·S² + x0·S³), odd x7 + x5·S + x3·S² + x1·S³
    for (int i = 1; i <= 2; i++)
    {
        Sum4(t, x[6], x[4], x[2], x[0], 2 * i, s);
        ShiftIn(t, i, s);
        Sum4(u, x[7], x[5], x[3], x[1], 2 * i, s);
        signs |= Pair(t, u, v.subspan((6 + 2 * i) * e, e), v.subspan((7 + 2 * i) * e, e)) ? 1 << (3 + i) : 0;
    }
    // 1/8 (times 8^7): x7 + 8·x6 + ... + 8^7·x0 = Sum4 of the odd / even parts
    Span q = v.subspan(12 * e, e);
    Sum4(t, x[7], x[5], x[3], x[1], 6, s);
    Sum4(u, x[6], x[4], x[2], x[0], 6, s);
    ShiftIn(u, 3, s);
    FullIntCore::Add(t, u, q);
#endif
    return signs;
}

void Karatsuba::Toom8(CSpan a, CSpan b, Span r, Span scratch, const Limits& lim)
{
    size_t la = a.size(), lb = b.size(), len = la + lb;
    size_t k = (la + 7) / 8;
    CSpan xa[8], xb[8];
    for (size_t i = 0; i < 7; i++)
    {
        xa[i] = a.subspan(la - (i + 1) * k, k);
        xb[i] = b.subspan(lb - (i + 1) * k, k);
    }
    xa[7] = a.subspan(0, la - 7 * k);
    xb[7] = b.subspan(0, lb - 7 * k);

    size_t e = k + 1;          // words of a value at a point (each < 2^22·X)
    size_t l = 2 * e;          // words of the products and of every interpolation value (< 2^44·X²)
    Span pa = scratch.subspan(0, 13 * e), pb = scratch.subspan(13 * e, 13 * e);
    Span tmp = scratch.subspan(26 * e, 3 * e);
    size_t o = 29 * e;
    Span buf[21];
    for (size_t i = 0; i < 21; i++) buf[i] = scratch.subspan(o + i * l, l);
    Span rest = scratch.subspan(o + 21 * l);

    int na = Evaluate8(xa, pa, e, tmp);
    int nb = na;
    if (Same(a, b)) pb = pa;
    else nb = Evaluate8(xb, pb, e, tmp);
    int ns = na ^ nb;

    // W: [0] 1, [1] -1, [2] 2, [3] -2, [4] 4, [5] -4, [6] 8, [7] -8, [8] h, [9] -h, [10] q, [11] -q, [12] o
    for (size_t i = 0; i < 13; i++)
        Mul(pa.subspan(i * e, e), pb.subspan(i * e, e), buf[i], rest, lim);
    Span w1 = buf[0], wm1 = buf[1], w2 = buf[2], wm2 = buf[3], w4 = buf[4], wm4 = buf[5], w8 = buf[6], wm8 = buf[7];
    Span wh = buf[8], wmh = buf[9], wq = buf[10], wmq = buf[11], wo = buf[12];
    Span s1 = buf[13], s2 = buf[14], s3 = buf[15], s4 = buf[16], s5 = buf[17], s6 = buf[18], T = buf[19];
    Span tl = buf[20];   // the generic shifts' temporary

    // c0 and c14 go straight into their final places in r; the 12k words between them are cleared
    Span c0 = r.subspan(len - 2 * k);
    Span c14 = r.subspan(0, len - 14 * k);
    Mul(xa[0], xb[0], c0, rest, lim);
    Mul(xa[7], xb[7], c14, rest, lim);
    std::memset(r.data() + (len - 14 * k), 0, 12 * k * sizeof(uint64_t));

    bool neg = false;

    // the pairs: O1 -> s1, E1 -> w1; O(4) -> wm1, E2 -> w2; O(16) -> wm2, E4 -> w4;
    // O(64) -> wm4, E8 -> w8; Oh (R4) -> wm8, Eh -> wh; Oq (R16) -> wmh, Eq -> wq
    neg |= Halves(w1, wm1, (ns & 1) != 0, s1, 1, w1, 1);
    neg |= Halves(w2, wm2, (ns & 2) != 0, wm1, 2, w2, 1);
    neg |= Halves(w4, wm4, (ns & 4) != 0, wm2, 3, w4, 1);
    neg |= Halves(w8, wm8, (ns & 8) != 0, wm4, 4, w8, 1);
    neg |= Halves(wh, wmh, (ns & 16) != 0, wm8, 2, wh, 1);
    neg |= Halves(wq, wmq, (ns & 32) != 0, wmh, 3, wq, 1);

    // even: A1 -> w1, A4 -> w2, A16 -> w4, A64 -> w8, R4 -> wh, R16 -> wq
    neg |= FullIntCore::Sub(w1, c0, w1) < 0;
    neg |= FullIntCore::Sub(w1, c14, w1) < 0;
    neg |= FullIntCore::Sub(w2, c0, w2) < 0;
    neg |= SubLsh(w2, c14, 14, tl);
    FullIntCore::ShiftRight(w2, 2, w2);
    neg |= FullIntCore::Sub(w4, c0, w4) < 0;
    neg |= SubLsh(w4, c14, 28, tl);
    FullIntCore::ShiftRight(w4, 4, w4);
    neg |= FullIntCore::Sub(w8, c0, w8) < 0;
    neg |= SubLsh(w8, c14, 42, tl);
    FullIntCore::ShiftRight(w8, 6, w8);
    neg |= SubLsh(wh, c0, 14, tl);
    neg |= FullIntCore::Sub(wh, c14, wh) < 0;
    FullIntCore::ShiftRight(wh, 2, wh);
    neg |= SubLsh(wq, c0, 28, tl);
    neg |= FullIntCore::Sub(wq, c14, wq) < 0;
    FullIntCore::ShiftRight(wq, 4, wq);
    // P4 -> wmq, Q4 -> w2 (signed), P16 -> wh, Q16 -> w4 (signed)
    FullIntCore::Add(w2, wh, wmq);
    bool nQ4 = SignedAdd(w2, false, wh, true, w2);
    FullIntCore::Add(w4, wq, wh);
    bool nQ16 = SignedAdd(w4, false, wq, true, w4);
    // odd, what needs no even coefficient: Z4 -> s2, V4 -> wm1, Z16 -> s3, V16 -> wm2 (V signed);
    // K1 = Z4 - 2^7·O1 -> s2, K2 = Z16 - 2^13·O1 -> s3
    FullIntCore::Add(wm1, wm8, s2);
    bool nV4 = SignedAdd(wm1, false, wm8, true, wm1);
    FullIntCore::Add(wm2, wmh, s3);
    bool nV16 = SignedAdd(wm2, false, wmh, true, wm2);
    neg |= SubLsh(s2, s1, 7, tl);
    neg |= SubLsh(s3, s1, 13, tl);

    // T1 = (P4 - 80·A1)/45 = 21p1 + 4p2 -> s4, T2 = (P16 - 4352·A1)/3825 = 273p1 + 16p2 -> s5
    MulSmall(w1, 80, T);
    neg |= FullIntCore::Sub(wmq, T, wmq) < 0;
    MulSmall(w1, 4352, T);
    neg |= FullIntCore::Sub(wh, T, wh) < 0;
    DivExact2(wmq, 45, s4, wh, 3825, s5);
    // U1 = (Q16 - 80·Q4)/2835 = 341q1 + 16q2 -> wq (signed), Y1 = (K2 - 400·K1)/42525 = 357u0 + 16u1 -> wh
    bool nU1 = Acc(w4, nQ16, w2, !nQ4, 80, T);
    MulSmall(s2, 400, T);
    neg |= FullIntCore::Sub(s3, T, s3) < 0;
    DivExact2(w4, 2835, wq, s3, 42525, wh);
    // p1 = (T2 - 4·T1)/189 -> s3, Y1x = (V16 - 272·V4)/48195 = 325x0 + 16x1 -> w4 (signed)
    neg |= SubLsh(s5, s4, 2, tl);
    bool nY1x = Acc(wm2, nV16, wm1, !nV4, 272, T);
    DivExact2(s5, 189, s3, wm2, 48195, w4);
    // p2 = (T1 - 21·p1)/4 -> s4, p3 = A1 - p1 - p2 -> w1
    MulSmall(s3, 21, T);
    neg |= FullIntCore::Sub(s4, T, s4) < 0;
    FullIntCore::ShiftRight(s4, 2, s4);
    neg |= FullIntCore::Sub(w1, s3, w1) < 0;
    neg |= FullIntCore::Sub(w1, s4, w1) < 0;
    // P(64) = p1·(1 + 2^30) + p2·(2^6 + 2^24) + p3·(2^12 + 2^18) -> s5;  Q64 = 2·A64 - P(64) -> w8
    std::memcpy(s5.data(), s3.data(), l * sizeof(uint64_t));
    AddLsh(s5, s3, 30, tl);
    AddLsh(s5, s4, 6, tl);
    AddLsh(s5, s4, 24, tl);
    AddLsh(s5, w1, 12, tl);
    AddLsh(s5, w1, 18, tl);
    FullIntCore::Add(w8, w8, w8);
    bool n = SignedAdd(w8, false, s5, true, w8);
    // q1 = (Q64 - 5376·Q4 - 963900·U1)/739552275 -> s5 (U2 = (Q64 - 5376·Q4)/240975 = 4433q1 + 64q2)
    n = Acc(w8, n, w2, !nQ4, 5376, T);
    n = Acc(w8, n, wq, !nU1, 963900, T);
    DivExact(w8, 739552275, s5);
    bool nq1 = n;
    // q2 = (U1 - 341·q1)/16 -> wq, q3 = (Q4 - 1023·q1 - 252·q2)/48 -> w8
    bool nq2 = Acc(wq, nU1, s5, !nq1, 341, T);
    FullIntCore::ShiftRight(wq, 4, wq);
    n = Acc(w2, nQ4, s5, !nq1, 1023, T);
    n = Acc(w2, n, wq, !nq2, 252, T);
    DivExact(w2, 48, w8);
    bool nq3 = n;
    // c2 -> wmq, c12 -> s3;  c4 -> wm2, c10 -> s4;  c6 -> w2, c8 -> w1
    neg |= Halves(s3, s5, nq1, wmq, 1, s3, 1);
    neg |= Halves(s4, wq, nq2, wm2, 1, s4, 1);
    neg |= Halves(w1, w8, nq3, w2, 1, w1, 1);
    Span c2 = wmq, c4 = wm2, c6 = w2, c8 = w1, c10 = s4, c12 = s3;

    // R64 = (Wo - 2^42·c0 - 2^36·c2 - ... - 2^6·c12 - c14)/8 -> wo
    neg |= SubLsh(wo, c0, 42, tl);
    neg |= SubLsh(wo, c2, 36, tl);
    neg |= SubLsh(wo, c4, 30, tl);
    neg |= SubLsh(wo, c6, 24, tl);
    neg |= SubLsh(wo, c8, 18, tl);
    neg |= SubLsh(wo, c10, 12, tl);
    neg |= SubLsh(wo, c12, 6, tl);
    neg |= FullIntCore::Sub(wo, c14, wo) < 0;
    FullIntCore::ShiftRight(wo, 3, wo);

    // Z64 -> w8, V64 -> wm4 (signed);  K3 = Z64 - 2^19·O1 -> w8
    FullIntCore::Add(wm4, wo, w8);
    bool nV64 = SignedAdd(wm4, false, wo, true, wm4);
    neg |= SubLsh(w8, s1, 19, tl);
    // Y2 = (K3 - 112896·K1)/15181425 = 4497u0 + 64u1 -> wq, Y2x = (V64 - 69888·V4)/15663375 = 4369x0 + 64x1 -> s5
    MulSmall(s2, 112896, T);
    neg |= FullIntCore::Sub(w8, T, w8) < 0;
    n = Acc(wm4, nV64, wm1, !nV4, 69888, T);
    DivExact2(w8, 15181425, wq, wm4, 15663375, s5);
    // u0 = (Y2 - 4·Y1)/3069 -> w8, x0 = (Y2x - 4·Y1x)/3069 -> wm4
    neg |= SubLsh(wq, wh, 2, tl);
    bool nx0 = Acc(s5, n, w4, !nY1x, 4, T);
    DivExact2(wq, 3069, w8, s5, 3069, wm4);
    // u1 = (Y1 - 357·u0)/16 -> wh, x1 = (Y1x - 325·x0)/16 -> w4
    MulSmall(w8, 357, T);
    neg |= FullIntCore::Sub(wh, T, wh) < 0;
    FullIntCore::ShiftRight(wh, 4, wh);
    bool nx1 = Acc(w4, nY1x, wm4, !nx0, 325, T);
    FullIntCore::ShiftRight(w4, 4, w4);
    // u2 = (K1 - 3969·u0 - 900·u1)/144 -> wq, x2 = (V4 - 4095·x0 - 1020·x1)/240 -> s5
    MulSmall(w8, 3969, T);
    neg |= FullIntCore::Sub(s2, T, s2) < 0;
    MulSmall(wh, 900, T);
    neg |= FullIntCore::Sub(s2, T, s2) < 0;
    DivExact(s2, 144, wq);
    n = Acc(wm1, nV4, wm4, !nx0, 4095, T);
    n = Acc(wm1, n, w4, !nx1, 1020, T);
    DivExact(wm1, 240, s5);
    bool nx2 = n;
    // w = c7 = O1 - u0 - u1 - u2 -> s1
    neg |= FullIntCore::Sub(s1, w8, s1) < 0;
    neg |= FullIntCore::Sub(s1, wh, s1) < 0;
    neg |= FullIntCore::Sub(s1, wq, s1) < 0;
    // c1 -> wmh, c13 -> w8;  c3 -> wm8, c11 -> wh;  c5 -> s6, c9 -> wq
    neg |= Halves(w8, wm4, nx0, wmh, 1, w8, 1);
    neg |= Halves(wh, w4, nx1, wm8, 1, wh, 1);
    neg |= Halves(wq, s5, nx2, s6, 1, wq, 1);

    if (neg) throw std::logic_error("Toom8: negative interpolation value (internal error)");

    // r += c1·X + ... + c13·X¹³  (in place; everything fits len words)
    AddAt(r, wmh, len - k);
    AddAt(r, c2, len - 2 * k);
    AddAt(r, wm8, len - 3 * k);
    AddAt(r, c4, len - 4 * k);
    AddAt(r, s6, len - 5 * k);
    AddAt(r, c6, len - 6 * k);
    AddAt(r, s1, len - 7 * k);
    AddAt(r, c8, len - 8 * k);
    AddAt(r, wq, len - 9 * k);
    AddAt(r, c10, len - 10 * k);
    AddAt(r, wh, len - 11 * k);
    AddAt(r, c12, len - 12 * k);
    AddAt(r, w8, len - 13 * k);
}

}  // namespace fullnumerics
