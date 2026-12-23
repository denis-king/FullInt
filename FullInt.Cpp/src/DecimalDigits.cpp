// The number of decimal digits, in integers only, as FullInt.Core/FullInt.DecimalDigits.cs: from
// the bit length b the digits are floor((b - 1)·log10 2) + 1 or one more; whether |x| reaches 10^d
// is decided by the bit length of 10^d where that is enough, then by the top 64 bits of 5^d with a
// proven error bound, and only when |x| is that close to 10^d exactly: |x| >= 10^d =
// 5^d·2^d exactly when floor(|x| / 2^d) >= 5^d, compared word by word without a shifted copy.
// Both logarithms are truncated 64-bit fractions, so an estimate can only fall short.
#include <fullnumerics/FullInt.h>
#include <fullnumerics/FullHelper.h>

#include <algorithm>
#include <cstdint>
#include <vector>

namespace fullnumerics
{

namespace detail
{

constexpr int64_t Pow5Cached = 1024;

// 5^d for d < Pow5Cached, from a table made once (5^1023 is 38 words)
const FullInt& Pow5Small(int64_t d)
{
    static const std::vector<FullInt> table = [] {
        std::vector<FullInt> t;
        t.reserve(Pow5Cached);
        t.emplace_back(1);
        for (int64_t i = 1; i < Pow5Cached; i++) t.push_back(t.back() * 5);
        return t;
    }();
    return table[static_cast<size_t>(d)];
}

FullInt Pow5Make(int64_t d)
{
    if (d <= INT32_MAX) return Pow(FullInt(5), static_cast<int>(d));
    FullInt h = Pow5Make(d >> 1), r = h * h;
    return (d & 1) ? r * 5 : r;
}

// the last long power is kept per thread: FullDecimal asks for the same scale again and again
const FullInt& Pow5Big(int64_t d)
{
    thread_local int64_t lastExponent = -1;
    thread_local FullInt last;
    if (lastExponent != d)
    {
        last = Pow5Make(d);
        lastExponent = d;
    }
    return last;
}

// whether 2·|x| < 10^k is certain from the bit length alone: 2·|x| < 2^(b+1) <= 2^c <= 10^k with
// c a lower bound of k·log2 10 (then the quotient by 10^k is 0 and rounds as below a half)
bool BelowHalfPow10(const FullInt& x, int k)
{
    constexpr uint64_t log2Of10Frac = 0x5269E12F346E2BF9ull;   // floor((log2(10) - 3)·2^64)
    uint64_t lo;
    uint64_t hi = FullHelper::BigMul(static_cast<uint64_t>(k), log2Of10Frac, &lo);
    int64_t c = 3 * static_cast<int64_t>(k) + static_cast<int64_t>(hi);
    return x.GetBitLength() + 1 <= c;
}

}  // namespace detail

namespace
{

using detail::Pow5Big;
using detail::Pow5Cached;
using detail::Pow5Small;

constexpr uint64_t Log10Of2 = 0x4D104D427DE7FBCCull;       // floor(log10(2)·2^64)
constexpr uint64_t Log2Of10Frac = 0x5269E12F346E2BF9ull;   // floor((log2(10) - 3)·2^64)
constexpr uint64_t SmallPow10[20] = {
    1ull, 10ull, 100ull, 1000ull, 10000ull, 100000ull, 1000000ull, 10000000ull, 100000000ull,
    1000000000ull, 10000000000ull, 100000000000ull, 1000000000000ull, 10000000000000ull,
    100000000000000ull, 1000000000000000ull, 10000000000000000ull, 100000000000000000ull,
    1000000000000000000ull, 10000000000000000000ull,
};

uint64_t MulHigh(uint64_t a, uint64_t b)
{
    uint64_t lo;
    return FullHelper::BigMul(a, b, &lo);
}

// (u + du)·2^ku >= (v + dv)·2^kv, ku and kv 0 or 1
bool Ge128(uint64_t u, uint64_t du, int ku, uint64_t v, uint64_t dv, int kv)
{
    uint64_t ul = u + du, uh = ul < u ? 1 : 0;
    uint64_t vl = v + dv, vh = vl < v ? 1 : 0;
    if (ku) { uh = (uh << 1) | (ul >> 63); ul <<= 1; }
    if (kv) { vh = (vh << 1) | (vl >> 63); vl <<= 1; }
    return uh != vh ? uh > vh : ul >= vl;
}

// |x| (w[0] != 0, n >= 2 words, b bits) against 10^d by the top 64 bits: 1 or -1 when that
// decides, 0 when it does not. 5^d ~ a·2^e by binary powering, every product truncated to its top
// 64 bits: the relative error at most doubles with a squaring and grows by 2^-63 with a
// truncation, under 4d·2^-63 in all, so a·2^e <= 5^d < (a + 16d + 64)·2^e.
int CompareTop(const uint64_t* w, int64_t b, int64_t d)
{
    uint64_t a = 1ull << 63;
    int64_t e = -63;
    for (int i = 63 - FullHelper::LeadingZeroCount(static_cast<uint64_t>(d)); i >= 0; i--)
    {
        uint64_t lo, hi = FullHelper::BigMul(a, a, &lo);
        if (hi >> 63) { a = hi; e = 2 * e + 64; }
        else { a = (hi << 1) | (lo >> 63); e = 2 * e + 63; }
        if ((d >> i) & 1)
        {
            hi = FullHelper::BigMul(a, 5, &lo);   // hi in 2..4
            int s = 64 - FullHelper::LeadingZeroCount(hi);
            a = (hi << (64 - s)) | (lo >> s);
            e += s;
        }
    }
    uint64_t margin = 16 * static_cast<uint64_t>(d) + 64;
    int64_t f = e + d;   // 10^d in [a·2^f, (a + margin)·2^f)
    int lz = FullHelper::LeadingZeroCount(w[0]);
    uint64_t x = lz == 0 ? w[0] : (w[0] << lz) | (w[1] >> (64 - lz));
    int64_t sx = b - 64;   // |x| in [x·2^sx, (x + 1)·2^sx)
    if (sx >= f + 2) return 1;    // |x| >= 2^(f+65) > (a + margin)·2^f
    if (sx <= f - 2) return -1;   // |x| < 2^(f+62) < a·2^f
    int kx = sx > f ? 1 : 0, kt = f > sx ? 1 : 0;   // in units of 2^min(sx, f)
    if (Ge128(x, 0, kx, a, margin, kt)) return 1;
    if (Ge128(a, 0, kt, x, 1, kx)) return -1;
    return 0;
}

// floor(x / 2^shift) against p; both most significant first, x[0] != 0, p normalized
int CompareShifted(const uint64_t* x, size_t xLen, int64_t shift, const uint64_t* p, size_t pLen)
{
    int64_t ws = shift >> 6;
    if (ws >= static_cast<int64_t>(xLen)) return -1;   // p >= 1
    int bs = static_cast<int>(shift & 63);
    size_t nX = xLen - static_cast<size_t>(ws);
    for (size_t j = std::max(nX, pLen); j-- > 0;)
    {
        uint64_t a = 0;
        if (j < nX)
        {
            size_t k = j + static_cast<size_t>(ws);   // little-endian index into x
            a = x[xLen - 1 - k] >> bs;
            if (bs != 0 && k + 1 < xLen) a |= x[xLen - 2 - k] << (64 - bs);
        }
        uint64_t q = j < pLen ? p[pLen - 1 - j] : 0;
        if (a != q) return a > q ? 1 : -1;
    }
    return 0;
}

}  // namespace

int64_t FullInt::GetDecimalDigitCount() const
{
    const uint64_t* w = Data();
    size_t n = size_;
    if (n == 1)
    {
        uint64_t v = w[0];
        if (v == 0) return 1;
        int t = ((64 - FullHelper::LeadingZeroCount(v)) * 1233) >> 12;   // 1233 / 4096 ~ log10 2
        return t + 1 - (v < SmallPow10[t] ? 1 : 0);
    }
    int64_t b = static_cast<int64_t>(n) * 64 - FullHelper::LeadingZeroCount(w[0]);
    // 10^k <= 2^(b-1) <= |x| for k = floor((b - 1)·log10 2): at least k + 1 digits
    int64_t d = static_cast<int64_t>(MulHigh(static_cast<uint64_t>(b - 1), Log10Of2)) + 1;
    for (;; d++)   // at most twice
    {
        // floor(d·log2 10) is c or c + 1; 10^d has that plus one bits
        int64_t c = 3 * d + static_cast<int64_t>(MulHigh(static_cast<uint64_t>(d), Log2Of10Frac));
        if (c + 2 <= b - 1) continue;   // 10^d < 2^(b-1) <= |x|
        if (c + 1 > b) return d;        // 10^d >= 2^b > |x|
        if (d < Pow5Cached)   // the cached power: decided at its top word but for a near tie
        {
            const FullInt& p = Pow5Small(d);
            if (CompareShifted(w, n, d, p.Data(), p.size_) < 0) return d;
            continue;
        }
        int pre = CompareTop(w, b, d);
        if (pre < 0) return d;
        if (pre > 0) continue;
        const FullInt& p = Pow5Big(d);
        if (CompareShifted(w, n, d, p.Data(), p.size_) < 0) return d;
    }
}

}  // namespace fullnumerics
