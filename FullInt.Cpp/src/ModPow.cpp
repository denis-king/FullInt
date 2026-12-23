// value^exponent mod modulus, as FullInt.Core/FullInt.ModPow.cs. Left-to-right sliding window over
// the exponent's bits (a table of the odd powers, one multiplication a window, a squaring a bit).
// An odd modulus works in Montgomery form (no division in the loop: each product is reduced by the
// modulus's word inverse, word by word, in the same pass); an even one multiplies and divides.
#include <fullnumerics/FullInt.h>
#include <fullnumerics/FullHelper.h>
#include <fullnumerics/Karatsuba.h>
#include <fullnumerics/Cpu.h>
#include <fullnumerics/kernels.h>

#include <algorithm>
#include <cstdint>
#include <stdexcept>
#include <utility>
#include <vector>

namespace fullnumerics
{

namespace detail   // the thresholds: not part of the API, tests move them through extern
{
// an odd modulus works in Montgomery form at any length (tests move this to take the plain way)
int ModPowMontgomeryUpTo = 1 << 30;
// from this many words the Montgomery product is built from whole products (the multiplication
// kernels: x·y, the low half by -m^-1, the product by m) instead of the one-pass loop; x64 MSVC
// against GMP, loop / products: 8 words 2.0x / 2.3x, 16 2.0x / 1.4x, 64 2.1x / 0.94x; x64 with the
// loop in asm (MontMul.asm), its time / the products': 12 words 0.76, 16 0.91, 20 0.89, 24 1.09, 32 1.34
int ModPowRedcFrom = FULLINT_X64 ? 22 : 12;
}  // namespace detail
using detail::ModPowMontgomeryUpTo;
using detail::ModPowRedcFrom;

namespace
{

using Words = std::vector<uint64_t>;

// window width by the exponent's length (the table costs 2^(k-1) products)
int WindowWidth(int64_t bits)
{
    return bits > 671 ? 6 : bits > 239 ? 5 : bits > 79 ? 4 : bits > 23 ? 3 : bits > 7 ? 2 : 1;
}

bool Bit(const Words& e, int64_t i) { return ((e[size_t(i >> 6)] >> (i & 63)) & 1) != 0; }

// The sliding window over the bits of e (top bit bits-1), on any representation: odd[j] holds
// x^(2j+1); mul(r, a, b) and sqr(r, a) write r, which never aliases a or b.
template <class T, class Alloc, class Mul, class Sqr>
T Slide(const std::vector<T>& odd, int k, const Words& e, int64_t bits, Alloc alloc, Mul mul, Sqr sqr, const T& one)
{
    T acc = alloc(), tmp = alloc();
    bool started = false;
    int64_t i = bits - 1;
    while (i >= 0)
    {
        if (!Bit(e, i))
        {
            if (started) { sqr(tmp, acc); std::swap(acc, tmp); }
            i--;
            continue;
        }
        // the longest window [i .. low] of at most k bits ending in a 1
        int64_t low = std::max<int64_t>(i - k + 1, 0);
        while (!Bit(e, low)) low++;
        int w = 0;
        for (int64_t j = i; j >= low; j--) w = (w << 1) | (Bit(e, j) ? 1 : 0);
        if (started)
        {
            for (int64_t j = i; j >= low; j--) { sqr(tmp, acc); std::swap(acc, tmp); }
            mul(tmp, acc, odd[size_t(w >> 1)]);
            std::swap(acc, tmp);
        }
        else
        {
            mul(acc, odd[size_t(w >> 1)], one);
            started = true;
        }
        i = low - 1;
    }
    return acc;
}

template <class T, class Alloc, class Mul, class Sqr>
std::vector<T> OddPowers(const T& x, int k, Alloc alloc, Mul mul, Sqr sqr)
{
    std::vector<T> odd(size_t(1) << (k - 1));
    odd[0] = x;
    if (odd.size() > 1)
    {
        T x2 = alloc();
        sqr(x2, x);
        for (size_t j = 1; j < odd.size(); j++)
        {
            odd[j] = alloc();
            mul(odd[j], odd[j - 1], x2);
        }
    }
    return odd;
}

// ---- even modulus or long: multiplication and division ----

FullInt Plain(const FullInt& b, const Words& e, int64_t bits, const FullInt& m)
{
    FullInt t;
    auto mul = [&](FullInt& r, const FullInt& x, const FullInt& y)
    {
        Multiply(t, x, y);
        Remainder(r, t, m);
    };
    auto sqr = [&](FullInt& r, const FullInt& x) { mul(r, x, x); };
    auto alloc = [] { return FullInt(); };
    int k = WindowWidth(bits);
    auto odd = OddPowers(b, k, alloc, mul, sqr);
    return Slide(odd, k, e, bits, alloc, mul, sqr, FullInt(1));
}

// ---- odd modulus: Montgomery form, x·R mod m with R = 2^(64n) ----

// -m^-1 mod 2^64 for odd m: Newton's iteration doubles the correct bits (3, 6, ... 96)
uint64_t NegInverse(uint64_t m)
{
    uint64_t x = m;   // m·m ≡ 1 mod 8: 3 bits
    for (int i = 0; i < 5; i++) x *= 2 - m * x;
    return 0 - x;
}

// r = x·y·R^-1 mod m (x, y < m; r must not alias x or y), operand by operand (CIOS): each word of y
// is multiplied in, then one multiple of m clears the lowest word and the sum moves down a word.
// t: n + 2 words of scratch.
void MontMul(uint64_t* r, const uint64_t* x, const uint64_t* y, const uint64_t* m, size_t n, uint64_t inv, uint64_t* t)
{
#if FULLINT_X64
    (void)t;   // x64/MontMul.asm keeps the running sum in r
    if (KernelChoice::MulAdx()) Fullint64MontMulWIN_adx(r, x, y, m, (int)n, inv);
    else Fullint64MontMulWIN(r, x, y, m, (int)n, inv);
#else
    std::fill(t, t + n + 2, 0);
    for (size_t i = 0; i < n; i++)
    {
        uint64_t yi = y[i], c = 0, hi, lo;
        for (size_t j = 0; j < n; j++)
        {
            hi = FullHelper::BigMul(x[j], yi, &lo);
            lo += t[j];
            hi += lo < t[j];
            lo += c;
            hi += lo < c;
            t[j] = lo;
            c = hi;
        }
        uint64_t s = t[n] + c;
        t[n + 1] += s < c;
        t[n] = s;

        uint64_t q = t[0] * inv;
        hi = FullHelper::BigMul(q, m[0], &lo);
        lo += t[0];
        c = hi + (lo < t[0]);   // lo is 0
        for (size_t j = 1; j < n; j++)
        {
            hi = FullHelper::BigMul(q, m[j], &lo);
            lo += t[j];
            hi += lo < t[j];
            lo += c;
            hi += lo < c;
            t[j - 1] = lo;
            c = hi;
        }
        s = t[n] + c;
        t[n - 1] = s;
        t[n] = t[n + 1] + (s < c);
        t[n + 1] = 0;
    }
    // t < 2m: subtract m once if t >= m
    bool ge = t[n] != 0;
    if (!ge)
    {
        ge = true;
        for (size_t j = n; j-- > 0;)
            if (t[j] != m[j]) { ge = t[j] > m[j]; break; }
    }
    if (ge)
    {
        uint64_t borrow = 0;
        for (size_t j = 0; j < n; j++)
        {
            uint64_t a = t[j], d = a - m[j] - borrow;
            borrow = (a < m[j] || (a == m[j] && borrow != 0)) ? 1 : 0;
            r[j] = d;
        }
    }
    else
    {
        std::copy(t, t + n, r);
    }
#endif
}

Words ToLength(const FullInt& v, size_t n)
{
    Words w = v.ToWords(WordOrder::LeastSignificantFirst);
    w.resize(n);
    return w;
}

FullInt Montgomery(const FullInt& b, const Words& e, int64_t bits, const Words& mw)
{
    size_t n = mw.size();
    uint64_t inv = NegInverse(mw[0]);
    FullInt m = FullInt::FromWords(mw, WordOrder::LeastSignificantFirst);
    int shift = int(64 * n);
    Words x = ToLength((b << shift) % m, n);             // b·R mod m
    Words one(n);
    one[0] = 1;                                          // MontMul(a, 1) = a·R^-1: out of the form

    int k = WindowWidth(bits);
#if FULLINT_X64
    // the window straight on raw words, the kernel by pointer (no vectors swapped, no lambdas, no
    // choice of kernel a product): 2 words 0.7-0.8 of the generic window's time, 4 0.87, 8 0.95
    auto f = KernelChoice::MulAdx() ? &Fullint64MontMulWIN_adx : &Fullint64MontMulWIN;
    int ni = (int)n;
    size_t count = size_t(1) << (k - 1);
    Words tab(count * n), buf(2 * n);
    uint64_t* tp = tab.data();
    std::copy(x.begin(), x.end(), tp);
    if (count > 1)
    {
        f(buf.data(), tp, tp, mw.data(), ni, inv);   // x²
        for (size_t j = 1; j < count; j++) f(tp + j * n, tp + (j - 1) * n, buf.data(), mw.data(), ni, inv);
    }
    uint64_t* acc = buf.data();
    uint64_t* tmp = acc + n;
    const uint64_t* ep = e.data();
    const uint64_t* mp = mw.data();
    auto bit = [ep](int64_t i) { return ((ep[size_t(i >> 6)] >> (i & 63)) & 1) != 0; };
    bool started = false;
    int64_t i = bits - 1;
    while (i >= 0)
    {
        if (!bit(i))
        {
            f(tmp, acc, acc, mp, ni, inv);
            std::swap(acc, tmp);
            i--;
            continue;
        }
        int64_t low = std::max<int64_t>(i - k + 1, 0);
        while (!bit(low)) low++;
        int w = 0;
        for (int64_t j = i; j >= low; j--) w = (w << 1) | (bit(j) ? 1 : 0);
        const uint64_t* o = tp + size_t(w >> 1) * n;
        if (started)
        {
            for (int64_t j = i; j >= low; j--) { f(tmp, acc, acc, mp, ni, inv); std::swap(acc, tmp); }
            f(tmp, acc, o, mp, ni, inv);
            std::swap(acc, tmp);
        }
        else
        {
            std::copy(o, o + n, acc);   // the first window: no squares of 1
            started = true;
        }
        i = low - 1;
    }
    Words r(n);
    f(r.data(), acc, one.data(), mp, ni, inv);
    return FullInt::FromWords(r, WordOrder::LeastSignificantFirst);
#else
    Words t(n + 2);
    auto mul = [&](Words& r, const Words& x, const Words& y) { MontMul(r.data(), x.data(), y.data(), mw.data(), n, inv, t.data()); };
    auto sqr = [&](Words& r, const Words& x) { mul(r, x, x); };
    auto alloc = [n] { return Words(n); };
    Words rR = ToLength((FullInt(1) << shift) % m, n);   // 1·R: the form's one
    auto odd = OddPowers(x, k, alloc, mul, sqr);
    Words acc = Slide(odd, k, e, bits, alloc, mul, sqr, rR);
    Words r(n);
    mul(r, acc, one);
    return FullInt::FromWords(r, WordOrder::LeastSignificantFirst);
#endif
}

// Montgomery with whole products, most significant word first, n words each: T = x·y (a square when
// x is y), q = (T mod R)·m' mod R with m' = -m^-1 mod R, then (T + q·m) / R: the low halves sum to
// 0 or exactly R, so only the carry of the low half is needed
struct Redc
{
    size_t n;
    Words m, mp, T, U, q;

    Redc(const FullInt& mod, size_t words) : n(words), T(2 * words), U(2 * words), q(words)
    {
        int bits = int(64 * n);
        FullInt mask = (FullInt(1) << bits) - FullInt(1);
        FullInt x(-NegInverse(mod.ToWords(WordOrder::LeastSignificantFirst)[0]));   // m^-1 mod 2^64
        x = x & mask;
        for (int b = 64; b < bits; b *= 2) x = (x * (FullInt(2) - mod * x)) & mask;   // Newton: doubles the bits
        m = High(mod);
        mp = High((-x) & mask);
    }

    Words High(const FullInt& v) const
    {
        Words w = v.ToWords(WordOrder::MostSignificantFirst);
        if (w.size() < n) w.insert(w.begin(), n - w.size(), 0);
        return w;
    }

    void Mul(Words& r, const Words& x, const Words& y)
    {
        Karatsuba::Multiply(CSpan(x), CSpan(y), Span(T));
        Karatsuba::MultiplyLow(CSpan(T).last(n), CSpan(mp), Span(q));
        Karatsuba::Multiply(CSpan(q), CSpan(m), Span(U));
        uint64_t c = 0;
        for (size_t j = n; j < 2 * n; j++) c |= T[j];
        c = c != 0;
        for (size_t j = n; j-- > 0;)
        {
            uint64_t s = T[j] + c;
            c = s < c;
            s += U[j];
            c += s < U[j];
            r[j] = s;
        }
        bool ge = c != 0;
        if (!ge)
        {
            ge = true;
            for (size_t j = 0; j < n; j++)
                if (r[j] != m[j]) { ge = r[j] > m[j]; break; }
        }
        if (ge)
        {
            uint64_t borrow = 0;
            for (size_t j = n; j-- > 0;)
            {
                uint64_t a = r[j], s = a - m[j] - borrow;
                borrow = (a < m[j] || (a == m[j] && borrow != 0)) ? 1 : 0;
                r[j] = s;
            }
        }
    }
};

FullInt MontgomeryRedc(const FullInt& b, const Words& e, int64_t bits, const FullInt& m, size_t n)
{
    Redc z(m, n);
    auto mul = [&](Words& r, const Words& x, const Words& y) { z.Mul(r, x, y); };
    auto sqr = [&](Words& r, const Words& x) { z.Mul(r, x, x); };
    auto alloc = [n] { return Words(n); };
    int shift = int(64 * n);
    Words x = z.High((b << shift) % m);
    Words rR = z.High((FullInt(1) << shift) % m);
    Words one(n);
    one[n - 1] = 1;
    int k = WindowWidth(bits);
    auto odd = OddPowers(x, k, alloc, mul, sqr);
    Words acc = Slide(odd, k, e, bits, alloc, mul, sqr, rR);
    Words r(n);
    z.Mul(r, acc, one);
    return FullInt::FromWords(r, WordOrder::MostSignificantFirst);
}

// one word: the same window on plain words - Montgomery with R = 2^64 for an odd modulus, the
// hardware division (or its substitute) for an even one
uint64_t OneWord(uint64_t b, const Words& e, int64_t bits, uint64_t m)
{
    auto alloc = [] { return uint64_t(0); };
    int k = WindowWidth(bits);
    if (m & 1)
    {
        uint64_t inv = NegInverse(m);
        auto mul = [&](uint64_t& r, uint64_t x, uint64_t y)
        {
            uint64_t lo, hi = FullHelper::BigMul(x, y, &lo);
            uint64_t ql, qh = FullHelper::BigMul(lo * inv, m, &ql);
            uint64_t s = hi + qh, t = s + (lo != 0);   // lo + ql is 0 or 2^64
            bool over = s < hi || t < s;
            if (over || t >= m) t -= m;
            r = t;
        };
        auto sqr = [&](uint64_t& r, uint64_t x) { mul(r, x, x); };
        uint64_t x, rR;
        FullHelper::Div128(b, 0, m, &x);    // b·R mod m
        FullHelper::Div128(1, 0, m, &rR);   // R mod m
        auto odd = OddPowers(x, k, alloc, mul, sqr);
        uint64_t acc = Slide(odd, k, e, bits, alloc, mul, sqr, rR), r;
        mul(r, acc, 1);
        return r;
    }
    auto mul = [&](uint64_t& r, uint64_t x, uint64_t y)
    {
        uint64_t lo, hi = FullHelper::BigMul(x, y, &lo);
        FullHelper::Div128(hi, lo, m, &r);
    };
    auto sqr = [&](uint64_t& r, uint64_t x) { mul(r, x, x); };
    auto odd = OddPowers(b, k, alloc, mul, sqr);
    return Slide(odd, k, e, bits, alloc, mul, sqr, uint64_t(1));
}

} // namespace

namespace detail   // for the Lucas test in Montgomery form (NumberTheory.cpp)
{
uint64_t MontNegInverse(uint64_t m) { return NegInverse(m); }
void MontMulWords(uint64_t* r, const uint64_t* x, const uint64_t* y, const uint64_t* m, size_t n, uint64_t inv, uint64_t* t)
{
    MontMul(r, x, y, m, n, inv, t);
}
}  // namespace detail

FullInt ModPow(const FullInt& value, const FullInt& exponent, const FullInt& modulus)
{
    if (exponent.IsNegative()) throw std::out_of_range("The exponent must be non-negative.");
    if (modulus.IsZero()) throw std::domain_error("division by zero");
    FullInt m = Abs(modulus);
    if (m.IsOne()) return FullInt();
    bool negate = value.IsNegative() && !exponent.IsEven();
    if (exponent.IsZero()) return FullInt(1);
    FullInt b = Abs(value) % m;
    if (b.IsZero()) return FullInt();
    Words e = exponent.ToWords(WordOrder::LeastSignificantFirst);
    int64_t bits = exponent.GetBitLength();

    Words mw = m.ToWords(WordOrder::LeastSignificantFirst);
    if (mw.size() == 1)
    {
        FullInt r(OneWord(b.ToWords(WordOrder::LeastSignificantFirst)[0], e, bits, mw[0]));
        return negate && !r.IsZero() ? -r : r;
    }
    FullInt r = m.IsEven() || mw.size() > size_t(ModPowMontgomeryUpTo) ? Plain(b, e, bits, m)
        : mw.size() >= size_t(ModPowRedcFrom) ? MontgomeryRedc(b, e, bits, m, mw.size())
        : Montgomery(b, e, bits, mw);
    return negate && !r.IsZero() ? -r : r;
}

} // namespace fullnumerics
