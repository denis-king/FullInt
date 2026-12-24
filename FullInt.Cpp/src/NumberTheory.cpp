// The Jacobi symbol, probable primes and the combinatorics, as FullInt.Core/FullInt.Primes.cs and
// FullInt.Combinatorics.cs (the rest of the number theory: Sqrt.cpp, Root.cpp, Gcd.cpp,
// ExtendedGcd.cpp, ModPow.cpp).
//
// JacobiSymbol: a reduced modulo n, then along Euclid's remainder sequence by the gcd's Lehmer passes
// with sure quotients, the symbol followed by the residues mod 8 (detail::JacobiLehmer in Gcd.cpp;
// from 384 words the half gcd first); on words once n fits in one. IsProbablePrime: Baillie-PSW - trial division by the primes below 1000, a strong test
// to base 2, a strong Lucas test with Selfridge's parameters (P = 1, Q = (1 - D) / 4, the first D
// of 5, -7, 9, ... with (D/n) = -1; a square rejected first); below 2^64 Miller-Rabin to the seven
// bases that decide every word (Sinclair's set) instead; rounds add strong
// tests to bases from a xorshift generator seeded by the value. NextProbablePrime and
// PrevProbablePrime: a window of candidates sieved at once by the primes below a bound that grows
// with the value, the test (without its trial division) only on what the sieve leaves. Factorial and
// Binomial: balanced product trees over words packed while the product fits; n! with its factors
// 2 taken out and put back by one shift.
#include <fullnumerics/FullInt.h>
#include <fullnumerics/FullHelper.h>

#include <algorithm>
#include <bit>
#include <cstdint>
#include <stdexcept>
#include <vector>

namespace fullnumerics
{

bool IsPerfectSquare(const FullInt& value);   // Sqrt.cpp
namespace detail
{
extern int ModPowRedcFrom;                     // ModPow.cpp
extern int JacobiHalfFrom;                     // Gcd.cpp
FullInt PrimeSearch(const FullInt& c, int dir);
}  // namespace detail
using detail::ModPowRedcFrom;
using detail::JacobiHalfFrom;

namespace detail   // ModPow.cpp
{
uint64_t MontNegInverse(uint64_t m);
void MontMulWords(uint64_t* r, const uint64_t* x, const uint64_t* y, const uint64_t* m, size_t n, uint64_t inv, uint64_t* t);
int JacobiLehmer(const std::vector<uint64_t>& x, const std::vector<uint64_t>& y, int s);   // Gcd.cpp
int JacobiHalf(const FullInt& x, const FullInt& y);                                        // Gcd.cpp

int JacobiWords(uint64_t a, uint64_t n)   // n odd, a < n
{
    int result = 1;
    while (a != 0)
    {
        int t = std::countr_zero(a);
        a >>= t;
        if ((t & 1) && ((n & 7) == 3 || (n & 7) == 5)) result = -result;
        if ((a & 3) == 3 && (n & 3) == 3) result = -result;
        uint64_t r = n % a;
        n = a;
        a = r;
    }
    return n == 1 ? result : 0;
}
}  // namespace detail

namespace
{

const std::vector<uint64_t>& SmallPrimes()   // the primes below 1000
{
    static const std::vector<uint64_t> primes = [] {
        std::vector<uint64_t> p;
        for (uint64_t q = 2; q < 1000; q++)
        {
            bool prime = true;
            for (uint64_t f = 2; f * f <= q; f++)
                if (q % f == 0)
                {
                    prime = false;
                    break;
                }
            if (prime) p.push_back(q);
        }
        return p;
    }();
    return primes;
}

// the odd primes below 1000 in products below 2^61 (one pass over the value a group)
const std::vector<std::vector<uint64_t>>& Groups()
{
    static const std::vector<std::vector<uint64_t>> groups = [] {
        std::vector<std::vector<uint64_t>> gs;
        std::vector<uint64_t> cur;
        uint64_t prod = 1;
        for (uint64_t q : SmallPrimes())
        {
            if (q == 2) continue;
            if (prod > ((1ull << 61) - 1) / q)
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

uint64_t LowWord(const FullInt& x) { return x.Words()[x.Length() - 1]; }

int Jacobi(const FullInt& a, const FullInt& n)   // n odd, positive
{
    if (n.IsOne()) return 1;
    FullInt x = a % n;
    if (x.IsNegative()) x += n;
    if (n.Length() == 1) return detail::JacobiWords(x.IsZero() ? 0 : LowWord(x), LowWord(n));
    if (n.GetBitLength() > int64_t(64) * JacobiHalfFrom) return detail::JacobiHalf(x, n);   // long: through the half gcd
    thread_local std::vector<uint64_t> xw, nw;   // the words low first, the buffers reused a thread
    auto fill = [](std::vector<uint64_t>& w, const FullInt& v) {
        auto m = v.Words();
        w.resize(m.size());
        for (size_t i = 0; i < m.size(); i++) w[i] = m[m.size() - 1 - i];
    };
    fill(xw, x);
    fill(nw, n);
    return detail::JacobiLehmer(xw, nw, 1);
}

// n odd > 1: the strong probable-prime test to base b
bool StrongProbable(const FullInt& n, const FullInt& b)
{
    FullInt nm1 = n - 1;
    int64_t s = TrailingZeros(nm1);
    FullInt d = nm1 >> static_cast<int>(s);
    FullInt x = ModPow(b, d, n);
    if (x.IsOne() || x == nm1) return true;
    for (int64_t i = 1; i < s; i++)
    {
        x = x * x % n;
        if (x == nm1) return true;
        if (x.IsOne()) return false;
    }
    return false;
}


bool BitOf(const FullInt& v, int64_t i)
{
    auto w = v.Words();
    size_t k = static_cast<size_t>(i >> 6);
    return k < w.size() && ((w[w.size() - 1 - k] >> (i & 63)) & 1);
}

// little-endian words modulo m (all below m)
bool IsZeroWords(const std::vector<uint64_t>& x)
{
    for (uint64_t w : x)
        if (w) return false;
    return true;
}

uint64_t SubWords(std::vector<uint64_t>& a, const std::vector<uint64_t>& b)   // a -= b, the borrow out
{
    uint64_t borrow = 0;
    for (size_t i = 0; i < a.size(); i++)
    {
        uint64_t x = a[i], y = b[i];
        a[i] = x - y - borrow;
        borrow = (x < y || (x == y && borrow)) ? 1 : 0;
    }
    return borrow;
}

uint64_t AddWords(std::vector<uint64_t>& a, const std::vector<uint64_t>& b)   // a += b, the carry out
{
    uint64_t c = 0;
    for (size_t i = 0; i < a.size(); i++)
    {
        uint64_t s = a[i] + c;
        c = s < c;
        s += b[i];
        c += s < b[i];
        a[i] = s;
    }
    return c;
}

bool LessWords(const std::vector<uint64_t>& a, const std::vector<uint64_t>& m)
{
    for (size_t i = m.size(); i-- > 0;)
        if (a[i] != m[i]) return a[i] < m[i];
    return false;
}

void AddMod(std::vector<uint64_t>& a, const std::vector<uint64_t>& b, const std::vector<uint64_t>& m)
{
    if (AddWords(a, b) || !LessWords(a, m)) SubWords(a, m);
}

void SubMod(std::vector<uint64_t>& a, const std::vector<uint64_t>& b, const std::vector<uint64_t>& m)
{
    if (SubWords(a, b)) AddWords(a, m);   // the carry out cancels the borrow
}

void HalfMod(std::vector<uint64_t>& a, const std::vector<uint64_t>& m)   // a / 2 mod m, m odd
{
    uint64_t top = (a[0] & 1) ? AddWords(a, m) : 0;
    size_t k = a.size();
    for (size_t i = 0; i + 1 < k; i++) a[i] = (a[i] >> 1) | (a[i + 1] << 63);
    a[k - 1] = (a[k - 1] >> 1) | (top << 63);
}

// The ladder in Montgomery form (x·R mod n, R = 2^(64k)) on little-endian words: the products by
// the one-pass Montgomery multiplication, the sums, differences and halves modulo n on the words
// ((x·R) / 2 = (x / 2)·R) - no division in the loop.
bool LucasMontgomery(const FullInt& n, size_t k, int64_t Dv, int64_t Qv, const FullInt& d, int64_t s)
{
    std::vector<uint64_t> m = n.ToWords(WordOrder::LeastSignificantFirst);
    uint64_t inv = detail::MontNegInverse(m[0]);
    std::vector<uint64_t> t(k + 2), tmp(k), tmp2(k);
    auto toForm = [&](int64_t v) {
        FullInt x = (FullInt(v) << static_cast<int>(64 * k)) % n;
        if (x.IsNegative()) x += n;
        std::vector<uint64_t> w = x.ToWords(WordOrder::LeastSignificantFirst);
        w.resize(k);
        return w;
    };
    std::vector<uint64_t> Dm = toForm(Dv), Q = toForm(Qv), U = toForm(1), V = toForm(1), Qk = Q;
    auto mul = [&](std::vector<uint64_t>& r, const std::vector<uint64_t>& x, const std::vector<uint64_t>& y) {
        detail::MontMulWords(tmp.data(), x.data(), y.data(), m.data(), k, inv, t.data());
        r = tmp;
    };
    auto doubleSub = [&](std::vector<uint64_t>& v, const std::vector<uint64_t>& q) {   // v = v² - 2q
        detail::MontMulWords(tmp.data(), v.data(), v.data(), m.data(), k, inv, t.data());
        SubMod(tmp, q, m);
        SubMod(tmp, q, m);
        v = tmp;
    };
    for (int64_t i = d.GetBitLength() - 2; i >= 0; i--)
    {
        mul(U, U, V);
        doubleSub(V, Qk);
        mul(Qk, Qk, Qk);
        if (BitOf(d, i))
        {
            tmp2 = U;
            AddMod(tmp2, V, m);
            HalfMod(tmp2, m);   // U_2k+1 = (U + V) / 2
            detail::MontMulWords(tmp.data(), Dm.data(), U.data(), m.data(), k, inv, t.data());
            AddMod(tmp, V, m);
            HalfMod(tmp, m);    // V_2k+1 = (D·U + V) / 2
            V = tmp;
            U = tmp2;
            mul(Qk, Qk, Q);
        }
    }
    if (IsZeroWords(U) || IsZeroWords(V)) return true;
    for (int64_t r = 1; r < s; r++)
    {
        doubleSub(V, Qk);
        if (IsZeroWords(V)) return true;
        mul(Qk, Qk, Qk);
    }
    return false;
}

// n odd > 1, not a square: the strong Lucas test with Selfridge's parameters
bool StrongLucas(const FullInt& n)
{
    int64_t dAbs = 5;
    bool dNeg = false;
    for (;;)
    {
        FullInt D(dNeg ? -dAbs : dAbs);
        int j = Jacobi(D, n);
        if (j == -1) break;
        if (j == 0 && Abs(D) != n) return false;   // a factor
        dAbs += 2;
        dNeg = !dNeg;
    }
    int64_t Dv = dNeg ? -dAbs : dAbs, Qv = (1 - Dv) / 4;   // P = 1
    FullInt np1 = n + 1;
    int64_t s = TrailingZeros(np1);
    FullInt d = np1 >> static_cast<int>(s);
    if (static_cast<int>(n.Length()) < ModPowRedcFrom) return LucasMontgomery(n, n.Length(), Dv, Qv, d, s);
    auto mod = [&](const FullInt& v) {
        FullInt r = v % n;
        return r.IsNegative() ? r + n : r;
    };
    auto half = [&](const FullInt& v) { return (v.IsEven() ? v : v + n) >> 1; };   // v / 2 mod n
    FullInt Dm = mod(FullInt(Dv)), Q = mod(FullInt(Qv));
    FullInt U(1), V(1), Qk = Q;
    for (int64_t i = d.GetBitLength() - 2; i >= 0; i--)
    {
        U = U * V % n;                  // U_2k = U_k·V_k
        V = mod(V * V - (Qk << 1));     // V_2k = V_k² - 2Q^k
        Qk = Qk * Qk % n;
        if (BitOf(d, i))
        {
            FullInt u2 = half(mod(U + V));   // U_2k+1 = (P·U + V) / 2
            V = half(mod(Dm * U + V));       // V_2k+1 = (D·U + P·V) / 2
            U = std::move(u2);
            Qk = Qk * Q % n;
        }
    }
    if (U.IsZero() || V.IsZero()) return true;
    for (int64_t r = 1; r < s; r++)
    {
        V = mod(V * V - (Qk << 1));
        if (V.IsZero()) return true;
        Qk = Qk * Qk % n;
    }
    return false;
}

// 1: prime, 0: composite, -1: undecided (no factor below 1000 and value >= 10^6)
int TrialDivision(const FullInt& value)
{
    if (value.GetBitLength() <= 20)
    {
        uint64_t v = value.IsZero() ? 0 : LowWord(value);
        if (v < 2) return 0;
        for (uint64_t p : SmallPrimes())
        {
            if (p * p > v) return 1;
            if (v % p == 0) return v == p ? 1 : 0;
        }
        return v < 1000000 ? 1 : -1;   // 997² < 10^6 <= 1009²
    }
    if (value.IsEven()) return 0;
    for (const auto& group : Groups())
    {
        uint64_t prod = 1;
        for (uint64_t q : group) prod *= q;
        uint64_t m = DivRem(nullptr, value, prod);
        for (uint64_t q : group)
            if (m % q == 0) return 0;
    }
    return -1;
}

// one word: Miller-Rabin to the seven bases that decide every n below 2^64 (Sinclair's set)
uint64_t MulMod(uint64_t a, uint64_t b, uint64_t n)
{
    uint64_t lo, hi = FullHelper::BigMul(a, b, &lo), r;
    FullHelper::Div128(hi, lo, n, &r);
    return r;
}

bool IsPrimeWord(uint64_t n)
{
    if (n < 2) return false;
    for (uint64_t p : SmallPrimes())
    {
        if (p * p > n) return true;
        if (n % p == 0) return n == p;
    }
    uint64_t d = n - 1;
    int s = std::countr_zero(d);
    d >>= s;
    for (uint64_t a0 : {2ull, 325ull, 9375ull, 28178ull, 450775ull, 9780504ull, 1795265022ull})
    {
        uint64_t a = a0 % n;
        if (a == 0) continue;
        uint64_t x = 1, b = a;
        for (uint64_t e = d; e; e >>= 1)
        {
            if (e & 1) x = MulMod(x, b, n);
            b = MulMod(b, b, n);
        }
        if (x == 1 || x == n - 1) continue;
        bool witness = true;
        for (int i = 1; i < s && witness; i++)
        {
            x = MulMod(x, x, n);
            if (x == n - 1) witness = false;
        }
        if (witness) return false;
    }
    return true;
}

bool ProbablePrime(const FullInt& value, int rounds)
{
    if (value.IsNegative()) return false;
    if (value.Length() == 1) return IsPrimeWord(LowWord(value));   // exact: rounds add nothing
    int t = TrialDivision(value);
    if (t >= 0) return t == 1;
    if (!StrongProbable(value, FullInt(2))) return false;
    if (IsPerfectSquare(value)) return false;
    if (!StrongLucas(value)) return false;
    if (rounds > 0)
    {
        auto w = value.Words();
        // the low word (Words() is most significant first), as in C#: both languages test the same bases
        uint64_t state = w[w.size() - 1] ^ (static_cast<uint64_t>(w.size()) << 32) ^ 0x9E3779B97F4A7C15ull;
        if (state == 0) state = 0x9E3779B97F4A7C15ull;   // xorshift stays at zero forever
        FullInt range = value - 4;
        std::vector<uint64_t> words(w.size() + 1);
        for (int i = 0; i < rounds; i++)
        {
            for (auto& x : words)
            {
                state ^= state << 13;
                state ^= state >> 7;
                state ^= state << 17;
                x = state;
            }
            FullInt b = FullInt(false, CSpan(words.data(), words.size())) % range + 3;
            if (!StrongProbable(value, b)) return false;
        }
    }
    return true;
}

// ---- combinatorics ----

FullInt Product(const std::vector<FullInt>& f, size_t lo, size_t hi)   // f[lo..hi)
{
    if (hi - lo == 1) return f[lo];
    if (hi - lo == 2) return f[lo] * f[lo + 1];
    size_t mid = (lo + hi) / 2;
    return Product(f, lo, mid) * Product(f, mid, hi);
}

void Pack(std::vector<FullInt>& leaves, uint64_t& acc, uint64_t factor)
{
    uint64_t lo, hi = FullHelper::BigMul(acc, factor, &lo);
    if (hi != 0)
    {
        leaves.emplace_back(acc);
        acc = factor;
    }
    else acc = lo;
}

}  // namespace

int JacobiSymbol(const FullInt& a, const FullInt& n)
{
    if (n.IsNegative() || n.IsZero() || n.IsEven()) throw std::out_of_range("n must be odd and positive.");
    return Jacobi(a, n);
}

bool IsProbablePrime(const FullInt& value, int rounds)
{
    if (rounds < 0) throw std::out_of_range("rounds must be non-negative.");
    return ProbablePrime(value, rounds);
}

namespace
{
FullInt Walk(FullInt c, int step)   // odd c, short: the test each odd number
{
    while (!ProbablePrime(c, 0)) c += FullInt(2 * step);
    return c;
}

// the odd primes below 2^16 (the prime search's sieve)
const std::vector<uint32_t>& SievePrimes()
{
    static const std::vector<uint32_t> primes = [] {
        std::vector<bool> composite(size_t(1) << 16);
        std::vector<uint32_t> list;
        for (size_t i = 3; i < composite.size(); i += 2)
        {
            if (composite[i]) continue;
            list.push_back(static_cast<uint32_t>(i));
            for (size_t j = i * i; j < composite.size(); j += 2 * i) composite[j] = true;
        }
        return list;
    }();
    return primes;
}

// ProbablePrime(n, 0) for an n > 1000 without a factor below 1000
bool AfterSieve(const FullInt& n)
{
    if (n.Length() == 1) return IsPrimeWord(LowWord(n));
    return StrongProbable(n, FullInt(2)) && !IsPerfectSquare(n) && StrongLucas(n);
}
}  // namespace

// From an odd c >= 2^20: the first probable prime c + 2j·dir, j = 0, 1, ... A window of j is sieved
// at once by the odd primes below a bound (q marks every q-th j from the first with c + 2j·dir ≡ 0
// mod q: j ≡ -dir·c / 2, 1/2 = (q + 1) / 2); only unmarked j reach the test, without its trial
// division. The bound grows with c (32·bits to 2^16, 1000 up to two words): a longer c makes each test dearer, a
// further sieve leaves fewer (about 2e^-γ / ln bound of the odd numbers). The window: about
// three times the expected gap.
FullInt detail::PrimeSearch(const FullInt& c, int dir)
{
    const auto& odd = SievePrimes();
    int64_t bits = c.GetBitLength();
    int64_t bound = bits <= 128 ? 1000 : std::min<int64_t>(int64_t(1) << 16, 32 * bits);   // short: the test is cheap
    size_t count = static_cast<size_t>(std::lower_bound(odd.begin(), odd.end(), static_cast<uint32_t>(bound)) - odd.begin());
    std::vector<uint64_t> residues(count);
    for (size_t i = 0; i < count;)
    {
        size_t j = i;
        uint64_t prod = 1;
        while (j < count && prod <= UINT64_MAX / odd[j]) prod *= odd[j++];
        uint64_t m = DivRem(nullptr, c, prod);
        for (; i < j; i++) residues[i] = m % odd[i];
    }
    size_t window = static_cast<size_t>(std::min<int64_t>(8192, std::max<int64_t>(128, c.GetBitLength())));
    std::vector<uint8_t> hit(window);
    for (uint64_t j0 = 0;; j0 += window)
    {
        std::fill(hit.begin(), hit.end(), uint8_t(0));
        for (size_t i = 0; i < count; i++)
        {
            uint64_t q = odd[i];
            uint64_t first = (dir > 0 ? (q - residues[i]) % q : residues[i]) * ((q + 1) / 2) % q;
            for (uint64_t j = (first + q - j0 % q) % q; j < window; j += q) hit[j] = 1;
        }
        for (size_t j = 0; j < window; j++)
        {
            if (hit[j]) continue;
            FullInt offset(2 * (j0 + j));
            FullInt candidate = dir > 0 ? c + offset : c - offset;
            if (candidate.GetBitLength() <= 20) return Walk(candidate, dir);   // below 2^20 going down
            if (AfterSieve(candidate)) return candidate;
        }
    }
}

FullInt NextProbablePrime(const FullInt& value)
{
    if (value < FullInt(2)) return FullInt(2);
    FullInt c = value + 1;
    if (c.IsEven())
    {
        if (c == FullInt(2)) return c;
        c += 1;
    }
    return c.GetBitLength() <= 20 ? Walk(c, 1) : detail::PrimeSearch(c, 1);
}

FullInt Factorial(int n)
{
    if (n < 0) throw std::out_of_range("n must be non-negative.");
    if (n < 2) return FullInt(1);
    std::vector<FullInt> leaves;
    uint64_t acc = 1;
    for (int i = 3; i <= n; i++)
    {
        uint64_t odd = static_cast<uint64_t>(i) >> std::countr_zero(static_cast<uint64_t>(i));
        if (odd > 1) Pack(leaves, acc, odd);
    }
    if (acc > 1 || leaves.empty()) leaves.emplace_back(acc);
    int twos = n - std::popcount(static_cast<unsigned>(n));
    return Product(leaves, 0, leaves.size()) << twos;
}

FullInt Binomial(const FullInt& n, int k)
{
    if (n.IsNegative()) throw std::out_of_range("n must be non-negative.");
    if (k < 0 || n < FullInt(k)) return FullInt(0);
    FullInt nk = n - k;
    if (nk < FullInt(k)) k = static_cast<int>(LowWord(nk));   // C(n, k) = C(n, n - k)
    if (k == 0) return FullInt(1);
    if (k == 1) return n;
    std::vector<FullInt> leaves;
    if (n.GetBitLength() <= 63)
    {
        uint64_t top = LowWord(n), acc = 1;
        for (int i = 0; i < k; i++) Pack(leaves, acc, top - static_cast<uint64_t>(i));
        leaves.emplace_back(acc);
    }
    else
        for (int i = 0; i < k; i++) leaves.push_back(n - i);
    return Product(leaves, 0, leaves.size()) / Factorial(k);   // exact
}

}  // namespace fullnumerics
