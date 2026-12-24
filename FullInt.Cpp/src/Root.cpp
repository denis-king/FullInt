// The n-th root truncated toward zero and the perfect-power test, as FullInt.Core/FullInt.Root.cs:
// precision doubling with one Newton step r' = ((n - 1)·r + x / r^(n-1)) / n per level lands on the
// floor or one above it (proved at Approx); long roots are taken of x·2^(32n), so the 32 extra bits
// decide without a power to check. A perfect power a^k is a p-th power for each prime p dividing
// k: p divides the multiplicity of 2 and of every prime below 1000 found by trial division (once
// means no); without small factors p < bits / 9.96. A power-residue sieve drops almost every p;
// for the rest the one candidate is the p-th root of the odd part modulo 2^k (2-adic Newton),
// checked modulo 2^61 - 1 first.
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

constexpr int64_t EstimateBits = 32;   // roots this short: the double's estimate, a few units off

// The floor of x^(1/n) or one above it. Short roots: the estimate, above the root by at most 3.
// Else a = Approx(top) + 1 for top = x >> nk, r = a·2^k, and one Newton step
// t = floor(((n - 1)·r + x / r^(n-1)) / n). r >= root (top's root < a) and e = r - root <= 4·2^k;
// from above the step lands at most (n - 1)/2 · e²/r above the root (AM-GM: never below it), and
// with k = rootBits/2 - g, root >= 2^(rootBits-2), 2^(2g) >= 64·(n - 1) that is below 1: t is the
// floor or one above.
FullInt Approx(const FullInt& x, int64_t bits, int n)
{
    if (n >= bits) return FullInt(1);
    int64_t rootBits = bits / n + 1;
    if (rootBits <= EstimateBits) return Estimate(x, bits, n);
    int g = (65 - std::countl_zero(64ull * static_cast<uint64_t>(n - 1))) / 2;   // 2^(2g) >= 64·(n - 1)
    int k = static_cast<int>(std::max<int64_t>(1, rootBits / 2 - g));
    FullInt top = x >> static_cast<int>(std::min<int64_t>(INT32_MAX, static_cast<int64_t>(n) * k));
    // r = a·2^k: r^(n-1) = a^(n-1)·2^((n-1)k), and floor(x / r^(n-1)) is exactly
    // floor((x >> (n-1)k) / a^(n-1)) - half the words in the power and the division
    FullInt a = Approx(top, top.GetBitLength(), n) + 1;
    FullInt q = (x >> static_cast<int>(std::min<int64_t>(INT32_MAX, static_cast<int64_t>(n - 1) * k))) / Pow(a, n - 1);
    return ((FullInt(n - 1) * a << k) + q) / n;
}

// x > 0, n >= 3: floor(x^(1/n)) and, when asked, the rest x - floor^n. Short roots: the double's
// estimate, fixed by powers. Longer: Approx of x·2^(32n) gives T, the floor of root·2^32 or one
// above it (proved at Approx), so T's low 32 bits not all zero means T >> 32 is the floor - one
// less in T cannot reach the bits above them: no power to check it (one, with chance 2^-32, when
// they are zero; the rest needs one anyway).
FullInt Magnitude(const FullInt& x, int n, FullInt* rest)
{
    int64_t bits = x.GetBitLength();
    if (n >= bits)   // 2^n > x
    {
        if (rest) *rest = x - 1;
        return FullInt(1);
    }
    if (bits / n + 1 <= EstimateBits)   // the estimate: a few units off, maybe below
    {
        FullInt t = Estimate(x, bits, n), power = Pow(t, n);
        while (power > x) power = Pow(t -= 1, n);
        for (FullInt p; (p = Pow(t + 1, n)) <= x; power = std::move(p)) t += 1;
        if (rest) *rest = x - power;
        return t;
    }
    if (bits / n + 1 <= 128)   // short: 32 more bits would cost a level; one power checks
    {
        FullInt t = Approx(x, bits, n), power = Pow(t, n);
        if (power > x) power = Pow(t -= 1, n);   // the floor or one above
        if (rest) *rest = x - power;
        return t;
    }
    constexpr int h = 32;
    FullInt big = Approx(x << (n * h), bits + static_cast<int64_t>(n) * h, n);
    FullInt t = big >> h, power;
    bool have = false;
    if (static_cast<uint32_t>(big.Words().back()) == 0 && (power = Pow(t, n), have = true, power > x))
    {
        t -= 1;   // the floor of root·2^32 was T - 1
        have = false;
    }
    if (rest) *rest = x - (have ? power : Pow(t, n));
    return t;
}

// the root and, when asked, x minus its n-th power (x >= 0 for an even n)
FullInt Root(const FullInt& x, int n, FullInt* remainder)
{
    if (n == 1 || x.IsZero() || Abs(x).IsOne())
    {
        FullInt r = x;   // the remainder may be x itself
        if (remainder) *remainder = FullInt(0);
        return r;
    }
    if (n == 2)
    {
        if (!remainder) return IntegerSqrt(x);
        return IntegerSqrtRem(x, *remainder);
    }
    FullInt rest, r = Magnitude(Abs(x), n, remainder ? &rest : nullptr);
    if (x.IsNegative())   // n odd
    {
        r = -r;
        rest = -rest;
    }
    if (remainder) *remainder = std::move(rest);
    return r;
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
// a prime that divides x once (x mod q² != 0, one pass) ends it without a copy of x; the copy is
// made only to divide out a repeated factor
void SmallFactors(const FullInt& x, int64_t& g)
{
    FullInt rest;
    const FullInt* cur = &x;
    for (const auto& group : SmallPrimeGroups())
    {
        uint64_t prod = 1;
        for (uint64_t q : group) prod *= q;
        uint64_t m = DivRem(nullptr, *cur, prod);
        for (uint64_t q : group)
        {
            if (m % q != 0) continue;
            if (DivRem(nullptr, *cur, q * q) != 0)   // once
            {
                g = 1;
                return;
            }
            if (cur == &x)
            {
                rest = x;
                cur = &rest;
            }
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
    return Root(value, degree, nullptr);
}

FullInt IntegerRootRem(const FullInt& value, int degree, FullInt& remainder)
{
    CheckRoot(value, degree);
    return Root(value, degree, &remainder);
}

namespace
{
constexpr int64_t MaxResidueQ = int64_t(1) << 24;   // the sieve for the q's goes no further

uint32_t PowMod32(uint64_t b, uint32_t e, uint32_t m)
{
    uint64_t r = 1;
    for (; e; e >>= 1, b = b * b % m)
        if (e & 1) r = r * b % m;
    return static_cast<uint32_t>(r);
}

// The p-th power residue sieve: for a prime q ≡ 1 (mod p) a p-th power is 0 modulo q or has
// (x mod q)^((q-1)/p) ≡ 1, which a random x meets with chance about 1/p. Each candidate p gets
// the first such q's until the chance is below 2^-12 (8 for p = 3, one from p = 4099); the
// residues come from one pass over x for each product of q's below 2^64. Returns the p that pass
// every q (a p with no q below the limit passes).
std::vector<int> ResidueSieve(const FullInt& x, const std::vector<int>& candidates)
{
    auto composite = Sieve(std::min<int64_t>(MaxResidueQ, 64 * static_cast<int64_t>(candidates.back()) + 1024));
    const auto& c = *composite;
    std::vector<uint32_t> qs;
    std::vector<size_t> first(candidates.size() + 1);
    for (size_t i = 0; i < candidates.size(); i++)
    {
        int64_t p = candidates[i];
        first[i] = qs.size();
        double need = 12 / std::log2(static_cast<double>(p));
        for (int64_t q = 2 * p + 1, found = 0; found < need && q < static_cast<int64_t>(c.size()); q += 2 * p)
            if (!c[static_cast<size_t>(q)])
            {
                qs.push_back(static_cast<uint32_t>(q));
                found++;
            }
    }
    first[candidates.size()] = qs.size();
    std::vector<uint32_t> residue(qs.size());
    for (size_t i = 0; i < qs.size();)
    {
        size_t j = i;
        uint64_t prod = 1;
        while (j < qs.size() && prod <= UINT64_MAX / qs[j]) prod *= qs[j++];
        uint64_t m = DivRem(nullptr, x, prod);
        for (; i < j; i++) residue[i] = static_cast<uint32_t>(m % qs[i]);
    }
    std::vector<int> passing;
    for (size_t i = 0; i < candidates.size(); i++)
    {
        bool pass = true;
        for (size_t t = first[i]; t < first[i + 1] && pass; t++)
            pass = residue[t] == 0 || PowMod32(residue[t], (qs[t] - 1) / static_cast<uint32_t>(candidates[i]), qs[t]) == 1;
        if (pass) passing.push_back(candidates[i]);
    }
    return passing;
}
}  // namespace

bool IsPerfectPower(const FullInt& value)
{
    if (value.IsZero() || (value.Length() == 1 && value.Words()[0] == 1)) return true;   // 0, 1, -1
    bool negative = value.IsNegative();
    int64_t tz = TrailingZeros(value);   // of the magnitude
    if (tz == 1) return false;           // 2 divides it once
    FullInt oddCopy;
    if (negative || tz != 0) oddCopy = Abs(value) >> static_cast<int>(tz);
    const FullInt& odd = negative || tz != 0 ? oddCopy : value;   // no copy for the common odd x > 0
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
    if (!negative && (g == 0 || (g & 1) == 0) && IsPerfectSquare(value)) return true;
    // no small factor: a root is above 1000 > 2^9.96, so p < bits / 9.96
    int64_t maxP = g != 0 ? std::min(g, bits) : bits / 9;
    std::vector<int> candidates;
    {
        auto composite = Sieve(maxP);
        for (int64_t p = 3; p <= maxP; p += 2)
            if (!(*composite)[static_cast<size_t>(p)] && (g == 0 || g % p == 0)) candidates.push_back(static_cast<int>(p));
    }
    if (candidates.empty()) return false;
    uint64_t xMod = DivRem(nullptr, odd, M61);
    for (int p : ResidueSieve(odd, candidates))
        if (IsPower(odd, bits, p, xMod)) return true;
    return false;
}

}  // namespace fullnumerics
