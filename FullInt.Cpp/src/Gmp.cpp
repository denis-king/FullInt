// GMP's other integer functions of everyday use, as FullInt.Core/FullInt.Gmp.cs: the exact
// quotient (the common factors of 2 shifted out; a one-word odd divisor by Hensel's division, one
// product a word from the low end; longer, the quotient-only division), the Kronecker symbol, the
// previous prime, Fibonacci and Lucas numbers by doubling, the primorial by a sieve and a product
// tree, a factor removed by squaring its powers, the rounded remainders, divisibility and the
// Hamming distance.
#include <fullnumerics/FullInt.h>
#include <fullnumerics/FullHelper.h>

#include <bit>
#include <cstdint>
#include <stdexcept>
#include <vector>

namespace fullnumerics
{
namespace detail
{
FullInt PrimeSearch(const FullInt& c, int dir);   // NumberTheory.cpp: the sieved prime search
}

namespace
{

uint64_t LowWordOf(const FullInt& x) { return x.IsZero() ? 0 : x.Words()[x.Length() - 1]; }

uint64_t InverseWord(uint64_t d)   // d odd: right to 3 bits, each Newton step doubles
{
    uint64_t x = d;
    for (int i = 0; i < 5; i++) x *= 2 - d * x;
    return x;
}

FullInt Hensel1(const FullInt& a, uint64_t d)
{
    std::vector<uint64_t> w = a.ToWords(WordOrder::LeastSignificantFirst), q(w.size());
    uint64_t inv = InverseWord(d), borrow = 0, lo;
    for (size_t i = 0; i < w.size(); i++)
    {
        uint64_t r = w[i] - borrow, carry = w[i] < borrow ? 1 : 0;
        uint64_t qi = r * inv;
        q[i] = qi;
        borrow = FullHelper::BigMul(qi, d, &lo) + carry;
    }
    return FullInt::FromWords(q, WordOrder::LeastSignificantFirst);
}

void Pack(std::vector<FullInt>& leaves, uint64_t& acc, uint64_t factor)
{
    uint64_t lo;
    if (FullHelper::BigMul(acc, factor, &lo) != 0)
    {
        leaves.emplace_back(acc);
        acc = factor;
    }
    else acc = lo;
}

FullInt Product(const std::vector<FullInt>& f, size_t lo, size_t hi)
{
    if (hi - lo == 1) return f[lo];
    if (hi - lo == 2) return f[lo] * f[lo + 1];
    size_t mid = (lo + hi) / 2;
    return Product(f, lo, mid) * Product(f, mid, hi);
}

// F(n), F(n + 1) by doubling: F(2k) = F(k)·(2F(k+1) - F(k)), F(2k+1) = F(k)^2 + F(k+1)^2
FullInt FibonacciPair(int n, FullInt& next)
{
    FullInt f(0), g(1);
    for (int bit = 30; bit >= 0; bit--)
    {
        FullInt f2 = f * ((g << 1) - f), g2 = f * f + g * g;
        if ((n >> bit) & 1) { f = g2; g = f2 + g2; }
        else { f = std::move(f2); g = std::move(g2); }
    }
    next = std::move(g);
    return f;
}

}  // namespace

FullInt DivExact(const FullInt& dividend, const FullInt& divisor)
{
    if (divisor.IsZero()) throw std::domain_error("division by zero");
    if (dividend.IsZero()) return FullInt(0);
    bool negative = dividend.IsNegative() != divisor.IsNegative();
    int tz = (int)TrailingZeroCount(divisor);
    FullInt ma = Abs(dividend) >> tz, mb = Abs(divisor) >> tz, q;
    if (mb.GetBitLength() <= 64)
    {
        uint64_t d = LowWordOf(mb);
        q = d == 1 ? ma : Hensel1(ma, d);
    }
    else q = ma / mb;
    return negative ? -q : q;
}

int KroneckerSymbol(const FullInt& a, const FullInt& n0)
{
    if (n0.IsZero()) return Abs(a).IsOne() ? 1 : 0;
    int s = 1;
    FullInt n = n0;
    if (n.IsNegative())
    {
        if (a.IsNegative()) s = -1;   // (a/-1) = the sign of a
        n = -n;
    }
    int64_t e = TrailingZeroCount(n);
    if (e > 0)
    {
        if (a.IsEven()) return 0;
        uint64_t a8 = LowWordOf(a & FullInt(7));   // (a/2): 1 for a = ±1 mod 8, -1 for ±3
        if ((e & 1) && (a8 == 3 || a8 == 5)) s = -s;
        n = n >> (int)e;
    }
    if (n.IsOne()) return s;
    FullInt am = a % n;
    if (am.IsNegative()) am += n;
    return s * JacobiSymbol(am, n);
}

FullInt PrevProbablePrime(const FullInt& value)
{
    if (value <= FullInt(2)) throw std::out_of_range("There is no prime below value.");
    if (value == FullInt(3)) return FullInt(2);
    FullInt c = value - 1;
    if (c.IsEven()) c -= FullInt(1);
    if (c.GetBitLength() > 21) return detail::PrimeSearch(c, -1);
    while (!IsProbablePrime(c)) c -= FullInt(2);
    return c;
}

FullInt Fibonacci(int n)
{
    if (n < 0) throw std::out_of_range("n must be non-negative.");
    FullInt next;
    return FibonacciPair(n, next);
}

FullInt Lucas(int n)
{
    if (n < 0) throw std::out_of_range("n must be non-negative.");
    FullInt next, f = FibonacciPair(n, next);   // L(n) = 2·F(n + 1) - F(n)
    return (next << 1) - f;
}

FullInt Primorial(int n)
{
    if (n < 0) throw std::out_of_range("n must be non-negative.");
    if (n < 2) return FullInt(1);
    std::vector<FullInt> leaves;
    uint64_t acc = 2;
    int half = (n - 1) / 2;   // index i is 2i + 1
    std::vector<bool> composite((size_t)half + 1);
    for (int i = 1; i <= half; i++)
    {
        if (composite[(size_t)i]) continue;
        int64_t p = 2 * (int64_t)i + 1;
        Pack(leaves, acc, (uint64_t)p);
        for (int64_t j = p * p; j <= n; j += 2 * p) composite[(size_t)(j / 2)] = true;
    }
    leaves.emplace_back(acc);
    return Product(leaves, 0, leaves.size());
}

FullInt RemoveFactor(const FullInt& value, const FullInt& factor, int64_t& count)
{
    if (factor.IsZero() || Abs(factor).IsOne()) throw std::out_of_range("factor must not be 0, 1 or -1.");
    count = 0;
    if (value.IsZero()) return FullInt(0);
    FullInt f = Abs(factor);
    if (f.GetBitLength() - 1 == TrailingZeroCount(f))   // a power of two: a shift
    {
        int64_t k = TrailingZeroCount(f);
        count = TrailingZeroCount(value) / k;
        FullInt r = value >> (int)(count * k);
        return factor.IsNegative() && (count & 1) ? -r : r;
    }
    std::vector<FullInt> powers{f};
    FullInt v = value, q, r;
    while (true)   // up: f^(2^i) while it divides
    {
        const FullInt& p = powers.back();
        q = DivRem(v, p, r);
        if (!r.IsZero()) break;
        v = q;
        count += int64_t(1) << (powers.size() - 1);
        if (p.GetBitLength() * 2 > v.GetBitLength() + 1) break;
        powers.push_back(p * p);
    }
    for (size_t i = powers.size(); i-- > 0;)   // down: each smaller power, again while it divides
    {
        q = DivRem(v, powers[i], r);
        if (r.IsZero()) { v = q; count += int64_t(1) << i; i++; }
    }
    return factor.IsNegative() && (count & 1) ? -v : v;
}

FullInt DivRem(const FullInt& dividend, const FullInt& divisor, RoundingMode mode, FullInt& remainder)
{
    FullInt q = Divide(dividend, divisor, mode);
    remainder = dividend - q * divisor;
    return q;
}

FullInt Remainder(const FullInt& dividend, const FullInt& divisor, RoundingMode mode)
{
    FullInt r;
    (void)DivRem(dividend, divisor, mode, r);
    return r;
}

bool IsDivisible(const FullInt& value, const FullInt& divisor)
{
    if (divisor.IsZero()) return value.IsZero();
    if (value.IsZero()) return true;
    int64_t tz = TrailingZeroCount(divisor);
    if (TrailingZeroCount(value) < tz) return false;   // the factors of 2 decide first
    if (divisor.GetBitLength() - tz <= 64)
    {
        uint64_t odd = LowWordOf(Abs(divisor) >> (int)tz);
        return odd == 1 || DivRem(nullptr, Abs(value), odd) == 0;
    }
    return (value % divisor).IsZero();
}

int64_t HammingDistance(const FullInt& a, const FullInt& b)
{
    if (a.IsNegative() != b.IsNegative()) return INT64_MAX;
    return PopCount(a ^ b);   // non-negative: one sign
}

}  // namespace fullnumerics
