// The n-th root truncated toward zero and the perfect-power test, as FullInt.Core/FullInt.Root.cs:
// Newton's iteration r' = ((n - 1)·r + x / r^(n-1)) / n from above (precision doubling) falls to
// the floor of the root and stops there. A perfect power a^k is a p-th power for each prime p
// dividing k: p divides the multiplicity of 2 and of every prime below 1000 found by trial
// division (once means no); without small factors p < bits / 9.96. The one candidate for each p
// is the p-th root of the odd part modulo 2^k (2-adic Newton), checked modulo 2^61 - 1 first.
#include <fullnumerics/FullInt.h>
#include <fullnumerics/FullHelper.h>

#include <bit>
#include <vector>
#include <mutex>
#include <memory>
#include <algorithm>
#include <cmath>
#include <cstdint>
#include <stdexcept>

namespace fullnumerics
{

bool IsPerfectSquare(const FullInt& value);   // Sqrt.cpp

namespace
{

// an overestimate of x^(1/n) below 2^53: 2^(log2(x) / n) from x's top 64 bits, raised by 2^-40 and one
FullInt Estimate(const FullInt& x, int64_t bits, int n)
{
    auto w = x.Words();
    int lz = FullHelper::LeadingZeroCount(w[0]);
    uint64_t m = w.size() > 1 && lz != 0 ? (w[0] << lz) | (w[1] >> (64 - lz)) : w[0] << lz;
    double log2 = static_cast<double>(bits - 64) + std::log2(static_cast<double>(m)) + 1e-12;
    return FullInt(static_cast<uint64_t>(std::ceil(std::exp2(log2 / n) * (1 + 1.0 / static_cast<double>(1ll << 40))))) + 1;
}

// x > 0, n >= 3. Precision doubling: the root of x's top part (half the root's bits), shifted up
// and raised by one, is an overestimate good to about half the bits; Newton from above then needs
// a step or two at full size.
FullInt Magnitude(const FullInt& x, int n)
{
    int64_t bits = x.GetBitLength();
    if (n >= bits) return FullInt(1);   // 2^n > x
    int64_t rootBits = bits / n + 1;
    FullInt r;
    if (rootBits <= 52)
    {
        r = Estimate(x, bits, n);
        while (Pow(r, n) <= x) r <<= 1;   // an overestimate for sure (small: cheap)
    }
    else
    {
        int k = static_cast<int>(rootBits / 2);
        FullInt top = x >> static_cast<int>(std::min<int64_t>(INT32_MAX, static_cast<int64_t>(n) * k));
        r = (Magnitude(top, n) + 1) << k;
    }
    FullInt n1(n - 1);
    // from above the iteration falls to floor(x^(1/n)) and stops there (t >= r only at it)
    for (;;)
    {
        FullInt t = (n1 * r + x / Pow(r, n - 1)) / n;
        if (t >= r) return r;
        r = std::move(t);
    }
}

FullInt Root(const FullInt& x, int n)
{
    if (n == 1 || x.IsZero() || Abs(x).IsOne()) return x;
    FullInt ax = Abs(x), r = n == 2 ? IntegerSqrt(ax) : Magnitude(ax, n);
    return x.IsNegative() ? -r : r;
}

// a sieve up to at least upTo, made once and grown on demand
std::shared_ptr<const std::vector<bool>> Sieve(int64_t upTo)
{
    static std::mutex lock;
    static std::shared_ptr<const std::vector<bool>> sieve = std::make_shared<const std::vector<bool>>(2, true);
    std::lock_guard<std::mutex> guard(lock);
    if (static_cast<int64_t>(sieve->size()) > upTo) return sieve;
    size_t n = static_cast<size_t>(std::max<int64_t>(upTo + 1, 2 * static_cast<int64_t>(sieve->size())));
    std::vector<bool> c(n, false);
    c[0] = c[1] = true;
    for (size_t i = 2; i * i < n; i++)
        if (!c[i])
            for (size_t j = i * i; j < n; j += i) c[j] = true;
    sieve = std::make_shared<const std::vector<bool>>(std::move(c));
    return sieve;
}

constexpr uint64_t M61 = (1ull << 61) - 1;   // a prime: the candidates' check

uint64_t MulMod61(uint64_t a, uint64_t b)
{
    uint64_t lo, hi = FullHelper::BigMul(a, b, &lo);
    uint64_t r = (lo & M61) + ((lo >> 61) | (hi << 3));   // 2^61 ≡ 1
    r = (r & M61) + (r >> 61);
    return r >= M61 ? r - M61 : r;
}

uint64_t PowMod61(uint64_t b, int64_t e)
{
    uint64_t r = 1;
    while (e)
    {
        if (e & 1) r = MulMod61(r, b);
        b = MulMod61(b, b);
        e >>= 1;
    }
    return r;
}

FullInt Low(const FullInt& v, int m) { return v & ((FullInt(1) << m) - 1); }

FullInt PowLow(const FullInt& y, int p, int m)   // y^p mod 2^m
{
    FullInt r(1);
    for (int i = 63 - std::countl_zero(static_cast<uint64_t>(p)); i >= 0; i--)
    {
        r = Low(r * r, m);
        if ((p >> i) & 1) r = Low(r * y, m);
    }
    return r;
}

// the p-th root of an odd x modulo 2^k (odd p: unique): y ≡ x^(-1/p) by Newton,
// y' = y·(1 + (1 - x·y^p) / p), doubling the bits; then x·y^(p-1)
FullInt RootLow(const FullInt& x, int p, int k)
{
    FullInt y(1), pInv = ModInverse(FullInt(p), FullInt(1) << k);
    for (int m = 1; m < k;)
    {
        int m2 = std::min(2 * m, k);
        FullInt e = Low((FullInt(1) << m2) + 1 - Low(Low(x, m2) * PowLow(y, p, m2), m2), m2);
        y = Low(y + Low(y * Low(e * pInv, m2), m2), m2);
        m = m2;
    }
    return Low(Low(x, k) * PowLow(y, p - 1, k), k);
}

// whether an odd x > 1 of the given bits is a p-th power, p an odd prime
bool IsPower(const FullInt& x, int64_t bits, int p, uint64_t xMod)
{
    int rootBits = static_cast<int>((bits + p - 1) / p);   // a root is below 2^rootBits
    FullInt r = RootLow(x, p, rootBits + 1);
    if (r.GetBitLength() > rootBits || r.IsOne()) return false;
    if (PowMod61(DivRem(nullptr, r, M61), p) != xMod) return false;
    return Pow(r, p) == x;
}

// the odd primes below 1000 grouped into products below 2^61 (one pass over x a group)
const std::vector<std::vector<uint64_t>>& SmallPrimeGroups()
{
    static const std::vector<std::vector<uint64_t>> groups = [] {
        std::vector<std::vector<uint64_t>> gs;
        std::vector<uint64_t> cur;
        uint64_t prod = 1;
        for (uint64_t q = 3; q < 1000; q += 2)
        {
            bool prime = true;
            for (uint64_t f = 3; f * f <= q; f += 2)
                if (q % f == 0)
                {
                    prime = false;
                    break;
                }
            if (!prime) continue;
            if (prod > M61 / q)
            {
                gs.push_back(cur);
                cur.clear();
                prod = 1;
            }
            cur.push_back(q);
            prod *= q;
        }
        if (!cur.empty()) gs.push_back(cur);
        return gs;
    }();
    return groups;
}

uint64_t Gcd64(uint64_t a, uint64_t b)
{
    while (b)
    {
        uint64_t t = a % b;
        a = b;
        b = t;
    }
    return a;
}

// g = gcd(g, the multiplicity of each prime below 1000 dividing x); stops at g = 1
void SmallFactors(const FullInt& x, int64_t& g)
{
    FullInt rest = x;
    for (const auto& group : SmallPrimeGroups())
    {
        uint64_t prod = 1;
        for (uint64_t q : group) prod *= q;
        uint64_t m = DivRem(nullptr, rest, prod);
        for (uint64_t q : group)
        {
            if (m % q != 0) continue;
            int64_t e = 0;
            while (DivRem(nullptr, rest, q) == 0)
            {
                (void)DivRem(&rest, rest, q);
                e++;
            }
            g = static_cast<int64_t>(Gcd64(static_cast<uint64_t>(g), static_cast<uint64_t>(e)));
            if (g == 1) return;
        }
    }
}

int64_t TrailingZeros(const FullInt& x)   // of |x|, x != 0
{
    auto w = x.Words();
    int64_t count = 0;
    for (size_t i = w.size(); i-- > 0;)
    {
        if (w[i] != 0) return count + std::countr_zero(w[i]);
        count += 64;
    }
    return count;
}

void CheckRoot(const FullInt& value, int degree)
{
    if (degree <= 0) throw std::out_of_range("The degree must be positive.");
    if (value.IsNegative() && (degree & 1) == 0) throw std::out_of_range("An even root of a negative value.");
}

}  // namespace

FullInt IntegerRoot(const FullInt& value, int degree)
{
    CheckRoot(value, degree);
    return Root(value, degree);
}

FullInt IntegerRootRem(const FullInt& value, int degree, FullInt& remainder)
{
    CheckRoot(value, degree);
    FullInt r = Root(value, degree);
    remainder = value - Pow(r, degree);
    return r;
}

bool IsPerfectPower(const FullInt& value)
{
    if (value.IsZero() || Abs(value).IsOne()) return true;
    bool negative = value.IsNegative();
    int64_t tz = TrailingZeros(value);   // of the magnitude
    if (tz == 1) return false;           // 2 divides it once
    FullInt ax = Abs(value);
    FullInt odd = ax >> static_cast<int>(tz);
    if (odd.IsOne())   // 2^tz: a power when tz has a prime factor (odd for a negative value)
    {
        if (!negative) return tz >= 2;
        while ((tz & 1) == 0) tz >>= 1;
        return tz >= 3;
    }
    int64_t bits = odd.GetBitLength();
    // the multiplicities of 2 and the primes below 1000: a power's exponent divides each
    int64_t g = tz;   // 0: no restriction yet
    SmallFactors(odd, g);
    if (g == 1) return false;
    if (!negative && (g == 0 || (g & 1) == 0) && IsPerfectSquare(ax)) return true;
    // no small factor: a root is above 1000 > 2^9.96, so p < bits / 9.96
    int64_t maxP = g != 0 ? std::min(g, bits) : bits / 9;
    auto composite = Sieve(maxP);
    uint64_t xMod = DivRem(nullptr, odd, M61);
    for (int64_t p = 3; p <= maxP; p += 2)
    {
        if ((*composite)[static_cast<size_t>(p)]) continue;
        if (g != 0 && g % p != 0) continue;
        if (IsPower(odd, bits, static_cast<int>(p), xMod)) return true;
    }
    return false;
}

}  // namespace fullnumerics
