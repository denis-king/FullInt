// Rounded division and the powers of 10, as FullInt.Core/FullIntEngine.Rounding.cs: a rounded
// quotient is the truncated one, moved one step away from zero when the mode asks for it; the
// halves are decided by comparing 2·|remainder| with |divisor| word by word, without a doubled copy.
#include <fullnumerics/FullInt.h>

#include <algorithm>
#include <cstdint>
#include <stdexcept>
#include <vector>

namespace fullnumerics
{

namespace detail
{
const FullInt& Pow5Small(int64_t d);   // DecimalDigits.cpp
const FullInt& Pow5Big(int64_t d);      // the last one kept per thread
bool BelowHalfPow10(const FullInt& x, int k);
constexpr int64_t Pow5Cached = 1024;
}  // namespace detail

namespace
{

constexpr uint64_t SmallPow10[20] = {
    1ull, 10ull, 100ull, 1000ull, 10000ull, 100000ull, 1000000ull, 10000000ull, 100000000ull,
    1000000000ull, 10000000000ull, 100000000000ull, 1000000000000ull, 10000000000000ull,
    100000000000000ull, 1000000000000000ull, 10000000000000000ull, 100000000000000000ull,
    1000000000000000000ull, 10000000000000000000ull,
};
constexpr int Pow10Cached = 1024;

void CheckMode(RoundingMode mode)
{
    if (static_cast<unsigned>(mode) > static_cast<unsigned>(RoundingMode::Ceiling))
        throw std::invalid_argument("FullInt: a rounding mode out of range");
}

void CheckExponent(int exponent)
{
    if (exponent < 0) throw std::out_of_range("exponent must be non-negative.");
}

// 10^k for k > 19: below Pow10Cached from a table made once (10^1023 is 54 words)
const FullInt& Pow10Small(int k)
{
    static const std::vector<FullInt> table = [] {
        std::vector<FullInt> t;
        t.reserve(Pow10Cached);
        t.emplace_back(1);
        for (int i = 1; i < Pow10Cached; i++) t.push_back(t.back() * 10);
        return t;
    }();
    return table[static_cast<size_t>(k)];
}

// 10^k from Pow10Cached on: the last one kept per thread
const FullInt& Pow10Big(int k)
{
    thread_local int lastExponent = -1;
    thread_local FullInt last;
    if (lastExponent != k)
    {
        last = detail::Pow5Big(k) << k;
        lastExponent = k;
    }
    return last;
}

bool RoundAway(RoundingMode mode, bool negative, int half, bool odd)
{
    switch (mode)
    {
    case RoundingMode::Down: return false;
    case RoundingMode::Up: return true;
    case RoundingMode::Floor: return negative;
    case RoundingMode::Ceiling: return !negative;
    case RoundingMode::HalfUp: return half >= 0;
    case RoundingMode::HalfDown: return half > 0;
    default: return half > 0 || (half == 0 && odd);   // HalfEven
    }
}

void StepAway(FullInt& q, bool negative)
{
    static const FullInt one(1), minusOne(-1);
    Add(q, q, negative ? minusOne : one);
}

// 2·r against d, magnitudes most significant first (normalized)
int CompareTwice(const uint64_t* r, size_t rn, const uint64_t* d, size_t dn)
{
    for (size_t j = std::max(rn + 1, dn); j-- > 0;)
    {
        uint64_t a = j < rn ? r[rn - 1 - j] << 1 : 0;   // word j (little-endian) of 2·r
        if (j > 0 && j - 1 < rn) a |= r[rn - j] >> 63;
        uint64_t b = j < dn ? d[dn - 1 - j] : 0;
        if (a != b) return a > b ? 1 : -1;
    }
    return 0;
}

thread_local FullInt scratch;   // a remainder or a shifted operand, briefly

}  // namespace

void Divide(FullInt& result, const FullInt& dividend, const FullInt& divisor, RoundingMode mode)
{
    CheckMode(mode);
    if (divisor.IsZero()) throw std::domain_error("division by zero");
    bool negative = dividend.IsNegative() != divisor.IsNegative();
    // |divisor| is needed after the division, which may write over it
    FullInt copy;
    const FullInt& d = &result == &divisor ? (copy = divisor) : divisor;
    FullInt& r = scratch;
    DivRem(result, r, dividend, d);
    if (r.IsZero()) return;
    auto rw = r.Words();
    auto dw = d.Words();
    int half = CompareTwice(rw.data(), rw.size(), dw.data(), dw.size());
    if (RoundAway(mode, negative, half, !result.IsEven())) StepAway(result, negative);
}

FullInt Divide(const FullInt& dividend, const FullInt& divisor, RoundingMode mode)
{
    FullInt r;
    Divide(r, dividend, divisor, mode);
    return r;
}

void MultiplyByPow10(FullInt& result, const FullInt& value, int exponent)
{
    CheckExponent(exponent);
    if (exponent <= 19)
    {
        Multiply(result, value, SmallPow10[exponent]);
        return;
    }
    // (value·5^k)·2^k: the multiplier a third shorter than 10^k, the shift last (linear) - shifted
    // first, value took k/64 zero low words into the product (2 words · 10^2000: 1.34 µs -> 0.13);
    // the product into the scratch, so result may be value
    FullInt& s = scratch;
    if (exponent < detail::Pow5Cached) Multiply(s, value, detail::Pow5Small(exponent));
    else Multiply(s, value, detail::Pow5Big(exponent));
    ShiftLeft(result, s, exponent);
}

FullInt MultiplyByPow10(const FullInt& value, int exponent)
{
    FullInt r;
    MultiplyByPow10(r, value, exponent);
    return r;
}

void DivideByPow10(FullInt& result, const FullInt& value, int exponent, RoundingMode mode)
{
    CheckMode(mode);
    CheckExponent(exponent);
    bool negative = value.IsNegative();
    if (exponent > 19 && detail::BelowHalfPow10(value, exponent))
    {
        // the quotient is 0 and |value| is below half of 10^k: no power, no division
        bool nonzero = !value.IsZero();
        result = FullInt(0);
        if (nonzero && RoundAway(mode, negative, -1, false)) StepAway(result, negative);
        return;
    }
    if (exponent > 19)
    {
        if (exponent < Pow10Cached) Divide(result, value, Pow10Small(exponent), mode);
        else Divide(result, value, Pow10Big(exponent), mode);
        return;
    }
    uint64_t p = SmallPow10[exponent];
    uint64_t rem = DivRem(&result, value, p);
    if (rem == 0) return;
    uint64_t rest = p - rem;   // 2·rem may not fit a word
    int half = rem > rest ? 1 : rem == rest ? 0 : -1;
    if (RoundAway(mode, negative, half, !result.IsEven())) StepAway(result, negative);
}

FullInt DivideByPow10(const FullInt& value, int exponent, RoundingMode mode)
{
    FullInt r;
    DivideByPow10(r, value, exponent, mode);
    return r;
}

// |value| >> exponent with value's sign; the round decided by bit exponent - 1 (the half) and any
// bit below it (more than half), without a division
void DivideByPow2(FullInt& result, const FullInt& value, int exponent, RoundingMode mode)
{
    CheckMode(mode);
    CheckExponent(exponent);
    bool negative = value.IsNegative();
    CSpan w = value.Words();   // the magnitude, most significant first
    auto bit = [&](int64_t j) {
        int64_t wi = (int64_t)w.size() - 1 - (j >> 6);
        return wi >= 0 && ((w[(size_t)wi] >> (j & 63)) & 1) != 0;
    };
    auto below = [&](int64_t j) {   // any bit in [0, j)
        int64_t full = j >> 6;
        for (int64_t i = 0; i < full && i < (int64_t)w.size(); i++)
            if (w[w.size() - 1 - (size_t)i] != 0) return true;
        int part = (int)(j & 63);
        return full < (int64_t)w.size() && part != 0 && (w[w.size() - 1 - (size_t)full] & ((uint64_t(1) << part) - 1)) != 0;
    };
    bool inexact = exponent > 0 && below(exponent);
    int half = !inexact ? 0 : bit(exponent - 1) ? (below(exponent - 1) ? 1 : 0) : -1;
    bool odd = bit(exponent);
    FullInt m = Abs(value) >> exponent;
    result = negative ? -m : std::move(m);
    if (inexact && RoundAway(mode, negative, half, odd)) StepAway(result, negative);
}

FullInt DivideByPow2(const FullInt& value, int exponent, RoundingMode mode)
{
    FullInt r;
    DivideByPow2(r, value, exponent, mode);
    return r;
}

void DivRemByPow10(FullInt& quotient, FullInt& remainder, const FullInt& value, int exponent)
{
    if (&quotient == &remainder) throw std::invalid_argument("The quotient and the remainder must be different numbers.");
    CheckExponent(exponent);
    if (exponent > 19 && detail::BelowHalfPow10(value, exponent))
    {
        // the quotient is 0, the remainder the value itself (read before quotient is written)
        if (&remainder != &value) remainder = value;
        quotient = FullInt(0);
        return;
    }
    if (exponent > 19)
    {
        if (exponent < Pow10Cached) DivRem(quotient, remainder, value, Pow10Small(exponent));
        else DivRem(quotient, remainder, value, Pow10Big(exponent));
        return;
    }
    bool negative = value.IsNegative();
    uint64_t rem = DivRem(&quotient, value, SmallPow10[exponent]);   // quotient may be value
    remainder = FullInt(rem);
    if (negative && rem != 0) remainder = -remainder;
}

FullInt DivRemByPow10(const FullInt& value, int exponent, FullInt& remainder)
{
    FullInt q;
    DivRemByPow10(q, remainder, value, exponent);
    return q;
}

}  // namespace fullnumerics
