// Port of FullDecimal/FullDecimal.Core (C# is master): + − ×, compare, the hash, the text form,
// rounding, the integer division, the conversions with double / float and the integers, roots and
// powers, Exp and the logarithms, trigonometry, the inverse and hyperbolic functions, pi and e.
#include <fullnumerics/FullDecimal.h>

#include <bit>
#include <charconv>
#include <cmath>
#include <cstring>
#include <memory>
#include <mutex>
#include <ostream>
#include <stdexcept>
#include <string>

namespace fullnumerics {

int32_t FullDecimal::CheckScale(int64_t scale)
{
    if (scale > MaxScale || scale < -MaxScale)
        throw std::overflow_error("FullDecimal: the scale " + std::to_string(scale) + " is outside +-" + std::to_string(MaxScale) + ".");
    return (int32_t)scale;
}

// ---------------------------------------------------------------- the binary form (C# FullDecimal.Bytes.cs)

static uint32_t ZigZag(int32_t scale) { return ((uint32_t)scale << 1) ^ (uint32_t)(scale >> 31); }

static size_t VarintLength(uint32_t z)
{
    size_t n = 1;
    for (; z >= 0x80; z >>= 7) n++;
    return n;
}

size_t FullDecimal::GetByteCount() const
{
    return VarintLength(ZigZag(scale_)) + mantissa_.GetByteCount();
}

bool FullDecimal::TryWriteBytes(std::span<uint8_t> destination, size_t& bytesWritten) const
{
    bytesWritten = 0;
    if (destination.size() < GetByteCount()) return false;
    uint32_t z = ZigZag(scale_);
    size_t k = 0;
    for (; z >= 0x80; z >>= 7) destination[k++] = (uint8_t)(z | 0x80);
    destination[k++] = (uint8_t)z;
    size_t n = 0;
    mantissa_.TryWriteBytes(destination.subspan(k), n);
    bytesWritten = k + n;
    return true;
}

std::vector<uint8_t> FullDecimal::ToBytes() const
{
    std::vector<uint8_t> result(GetByteCount());
    size_t n = 0;
    TryWriteBytes(result, n);
    return result;
}

FullDecimal FullDecimal::FromBytes(std::span<const uint8_t> bytes)
{
    const char* bad = "FullDecimal: the bytes are not a FullDecimal (a zigzag varint scale, then at least one mantissa byte)";
    size_t k = 0;
    uint64_t z = 0;
    for (int shift = 0;; shift += 7)
    {
        if (k == bytes.size() || shift > 28) throw std::invalid_argument(bad);
        uint8_t b = bytes[k++];
        z |= (uint64_t)(b & 0x7F) << shift;
        if (b < 0x80) break;
    }
    if (z > 0xFFFFFFFFull || k == bytes.size()) throw std::invalid_argument(bad);
    int64_t scale = (int64_t)(z >> 1) ^ -(int64_t)(z & 1);
    return FullDecimal(FullInt::FromBytes(bytes.subspan(k)), CheckScale(scale));
}

void FullDecimal::CheckDigits(int64_t estimate)
{
    if (estimate > ResourceDigits)
        throw std::overflow_error("FullDecimal: the result would have about " + std::to_string(estimate) + " digits, above the limit of " + std::to_string(ResourceDigits) + ".");
}

// ---------------------------------------------------------------- + − ×

namespace {

// an upper bound of the mantissa's digits from its words (19.27 a word): when even the bound stays
// below the resource limit, the exact count (a conversion) is not needed
int64_t DigitsAtMost(const FullDecimal& x) { return (int64_t)x.Mantissa().Length() * 1927 / 100 + 2; }

void CheckAddDigits(const FullDecimal& a, const FullDecimal& b, int32_t s)
{
    if (std::max(DigitsAtMost(a) + (s - a.Scale()), DigitsAtMost(b) + (s - b.Scale())) + 1 <= FullDecimal::ResourceDigits) return;
    int64_t da = a.IsZero() ? 0 : a.Precision() + (s - a.Scale()), db = b.IsZero() ? 0 : b.Precision() + (s - b.Scale());
    FullDecimal::CheckDigits((da > db ? da : db) + 1);
}

}  // namespace

void Add(FullDecimal& result, const FullDecimal& a, const FullDecimal& b)
{
    int32_t sa = a.Scale(), sb = b.Scale(), s = sa > sb ? sa : sb;
    if (sa == sb)   // into result's buffer: no new number per call (result may be an operand)
    {
        Add(result.mantissa_, a.mantissa_, b.mantissa_);
        result.scale_ = s;
        return;
    }
    CheckAddDigits(a, b, s);
    // a zero needs no alignment (and must not build 10^k for a far scale)
    FullInt m;
    if (sa < sb && !a.IsZero()) m = MultiplyByPow10(a.Mantissa(), sb - sa) + b.Mantissa();
    else if (sb < sa && !b.IsZero()) m = a.Mantissa() + MultiplyByPow10(b.Mantissa(), sa - sb);
    else m = a.Mantissa() + b.Mantissa();
    result = FullDecimal(std::move(m), s);
}

void Subtract(FullDecimal& result, const FullDecimal& a, const FullDecimal& b)
{
    int32_t sa = a.Scale(), sb = b.Scale(), s = sa > sb ? sa : sb;
    if (sa == sb)
    {
        Subtract(result.mantissa_, a.mantissa_, b.mantissa_);
        result.scale_ = s;
        return;
    }
    CheckAddDigits(a, b, s);
    FullInt m;
    if (sa < sb && !a.IsZero()) m = MultiplyByPow10(a.Mantissa(), sb - sa) - b.Mantissa();
    else if (sb < sa && !b.IsZero()) m = a.Mantissa() - MultiplyByPow10(b.Mantissa(), sa - sb);
    else m = a.Mantissa() - b.Mantissa();
    result = FullDecimal(std::move(m), s);
}

void Multiply(FullDecimal& result, const FullDecimal& a, const FullDecimal& b)
{
    int32_t s = FullDecimal::CheckScale((int64_t)a.Scale() + b.Scale());
    if (DigitsAtMost(a) + DigitsAtMost(b) > FullDecimal::ResourceDigits) FullDecimal::CheckDigits(a.Precision() + b.Precision());
    // into result's buffer (short products without a new number; result may be an operand, FullInt
    // handles that); the scale after, so an aliased operand's scale is read above
    Multiply(result.mantissa_, a.mantissa_, b.mantissa_);
    result.scale_ = s;
}

FullDecimal operator+(const FullDecimal& a, const FullDecimal& b) { FullDecimal r; Add(r, a, b); return r; }
FullDecimal operator-(const FullDecimal& a, const FullDecimal& b) { FullDecimal r; Subtract(r, a, b); return r; }
FullDecimal operator*(const FullDecimal& a, const FullDecimal& b) { FullDecimal r; Multiply(r, a, b); return r; }
FullDecimal operator-(const FullDecimal& a) { return FullDecimal(-a.Mantissa(), a.Scale()); }

// ---------------------------------------------------------------- compare, hash

int FullDecimal::Compare(const FullDecimal& left, const FullDecimal& right)
{
    // D5: by sign, then the adjusted exponent (digits − scale), only then aligned
    int sl = left.Sign(), sr = right.Sign();
    if (sl != sr) return sl < sr ? -1 : 1;
    if (sl == 0) return 0;
    int32_t scl = left.scale_, scr = right.scale_;
    if (scl == scr)
    {
        auto c = left.mantissa_ <=> right.mantissa_;
        return c < 0 ? -1 : c > 0 ? 1 : 0;
    }
    int64_t el = left.Precision() - scl, er = right.Precision() - scr;
    if (el != er) return el < er ? -sl : sl;
    // equal adjusted exponents: the scale difference is at most the digit count
    FullInt ma = Abs(left.mantissa_), mb = Abs(right.mantissa_);
    if (scl < scr) ma = MultiplyByPow10(ma, scr - scl);
    else mb = MultiplyByPow10(mb, scl - scr);
    auto c = ma <=> mb;
    return c < 0 ? -sl : c > 0 ? sl : 0;
}

namespace {

constexpr uint64_t HashP = (1ull << 61) - 1;

// a·b mod p for a, b < p: the product < 2^122; 2^61 ≡ 1
uint64_t MulMod(uint64_t a, uint64_t b) noexcept
{
    uint64_t lo, hi = FullHelper::BigMul(a, b, &lo);
    uint64_t r = (lo & HashP) + ((lo >> 61) | (hi << 3));
    r = (r & HashP) + (r >> 61);
    return r >= HashP ? r - HashP : r;
}

uint64_t PowMod(uint64_t b, uint64_t e) noexcept
{
    uint64_t r = 1;
    while (e != 0)
    {
        if (e & 1) r = MulMod(r, b);
        b = MulMod(b, b);
        e >>= 1;
    }
    return r;
}

// 10^-1 mod p, a constant (a dynamic initializer would run after other translation units' static
// containers used it, audit I9): p ≡ 1 (mod 10), so (9p + 1) / 10; the tests check 10 · Inv10 ≡ 1
constexpr uint64_t Inv10 = 2075258708292324556ull;

uint64_t Pow10Word(int k) noexcept
{
    uint64_t p = 1;
    while (k-- > 0) p *= 10;
    return p;
}

}  // namespace

namespace {

// the trailing zeros of q removed while scale > minScale (C# StripZeros): the zeros are at most the
// factors 2, so one division takes them all when q is k·10^z with z that large; otherwise galloping
// steps up, halving steps down
void StripZeros(FullInt& q, int64_t& scale, int64_t minScale)
{
    if (scale <= minScale || q.IsZero() || DivRem(nullptr, q, 10u) != 0) return;
    FullInt aq = Abs(q);
    int64_t z = std::min<int64_t>((aq & -aq).GetBitLength() - 1, scale - minScale);
    FullInt rem;
    if (z > 19)
    {
        FullInt qz = DivRemByPow10(q, (int)z, rem);
        if (rem.IsZero())
        {
            q = std::move(qz);
            scale -= z;
            return;
        }
    }
    int64_t step = 19, left = z;
    while (left > 0)
    {
        int64_t k = std::min(step, left);
        bool divides = k <= 19 ? DivRem(nullptr, q, Pow10Word((int)k)) == 0 : false;
        FullInt qk;
        if (k <= 19)
        {
            if (divides) qk = DivRemByPow10(q, (int)k, rem);
        }
        else
        {
            qk = DivRemByPow10(q, (int)k, rem);
            divides = rem.IsZero();
        }
        if (!divides)
        {
            if (k == 1) break;
            step = k / 2;
            left = k - 1;
            continue;
        }
        q = std::move(qk);
        scale -= k;
        left -= k;
        step = k * 2;
    }
}

}  // namespace

size_t FullDecimal::Hash() const noexcept
{
    // (m mod p) · (10⁻¹)^scale mod p: equal values give equal hashes whatever the scale
    if (mantissa_.IsZero()) return 0;
    uint64_t m = DivRem(nullptr, mantissa_, HashP);   // |m| mod p
    if (mantissa_.IsNegative() && m != 0) m = HashP - m;
    if (scale_ > 0) m = MulMod(m, PowMod(Inv10, (uint64_t)scale_));
    else if (scale_ < 0) m = MulMod(m, PowMod(10, (uint64_t)-(int64_t)scale_));
    return (size_t)m;
}

FullDecimal FullDecimal::StripTrailingZeros() const
{
    if (IsZero()) return FullDecimal();
    FullInt m = mantissa_;
    int64_t scale = scale_;
    StripZeros(m, scale, -MaxScale);
    return FullDecimal(std::move(m), (int32_t)scale);
}

// ---------------------------------------------------------------- text

std::string FullDecimal::ToString() const
{
    // the digits of the magnitude: one word into a buffer, longer through FullInt's text
    char small[24];
    std::string big;
    std::string_view digits;
    if (mantissa_.Length() == 1)
    {
        uint64_t v = mantissa_.Words()[0];
        char* p = small + sizeof small;
        do
        {
            *--p = (char)('0' + v % 10);
            v /= 10;
        } while (v != 0);
        digits = std::string_view(p, (size_t)(small + sizeof small - p));
    }
    else
    {
        big = mantissa_.ToString();
        digits = big;
        if (!digits.empty() && digits[0] == '-') digits.remove_prefix(1);
    }
    std::string out;
    out.reserve(digits.size() + 32);
    if (mantissa_.IsNegative()) out += '-';
    int64_t scale = scale_;
    int64_t adjusted = (int64_t)digits.size() - 1 - scale;
    if (scale == 0)
    {
        out += digits;
    }
    else if (scale > 0 && adjusted >= -28)
    {
        if ((int64_t)digits.size() > scale)
        {
            out += digits.substr(0, digits.size() - (size_t)scale);
            out += '.';
            out += digits.substr(digits.size() - (size_t)scale);
        }
        else
        {
            out += "0.";
            out.append((size_t)(scale - (int64_t)digits.size()), '0');
            out += digits;
        }
    }
    else
    {
        out += digits[0];
        if (digits.size() > 1)
        {
            out += '.';
            out += digits.substr(1);
        }
        out += adjusted < 0 ? "E-" : "E+";
        out += std::to_string(adjusted < 0 ? -adjusted : adjusted);
    }
    return out;
}

namespace {

enum class ParseStatus { Ok, Format, Overflow };

bool IsDigit(char c) { return c >= '0' && c <= '9'; }
bool IsSpace(char c) { return c == ' ' || c == '\t' || c == '\n' || c == '\r' || c == '\v' || c == '\f'; }

ParseStatus ParseCore(std::string_view s, FullDecimal& result)
{
    size_t i = 0, n = s.size();
    while (i < n && IsSpace(s[i])) i++;
    while (n > i && IsSpace(s[n - 1])) n--;
    bool negative = false;
    if (i < n && (s[i] == '+' || s[i] == '-')) { negative = s[i] == '-'; i++; }

    size_t intStart = i;
    while (i < n && IsDigit(s[i])) i++;
    size_t intEnd = i, fracStart = i, fracEnd = i;
    if (i < n && s[i] == '.')
    {
        fracStart = ++i;
        while (i < n && IsDigit(s[i])) i++;
        fracEnd = i;
    }
    size_t intLen = intEnd - intStart, fracLen = fracEnd - fracStart;
    if (intLen + fracLen == 0) return ParseStatus::Format;

    int64_t exponent = 0;
    bool huge = false;
    if (i < n && (s[i] == 'e' || s[i] == 'E'))
    {
        i++;
        bool expNegative = false;
        if (i < n && (s[i] == '+' || s[i] == '-')) { expNegative = s[i] == '-'; i++; }
        size_t expStart = i;
        while (i < n && IsDigit(s[i]))
        {
            if (exponent < (int64_t(1) << 40)) exponent = exponent * 10 + (s[i] - '0');
            else huge = true;
            i++;
        }
        if (i == expStart) return ParseStatus::Format;
        if (expNegative) exponent = -exponent;
    }
    if (i != n) return ParseStatus::Format;

    int64_t scale = (int64_t)fracLen - exponent;
    if (huge || scale > FullDecimal::MaxScale || scale < -FullDecimal::MaxScale) return ParseStatus::Overflow;

    if (intLen + fracLen <= 19)
    {
        // up to 19 digits: one word, no text copy
        uint64_t v = 0;
        for (size_t k = intStart; k < intEnd; k++) v = v * 10 + (uint64_t)(s[k] - '0');
        for (size_t k = fracStart; k < fracEnd; k++) v = v * 10 + (uint64_t)(s[k] - '0');
        result = FullDecimal(FullInt(negative && v != 0, std::span<const uint64_t>(&v, 1)), (int32_t)scale);
        return ParseStatus::Ok;
    }
    std::string digits;
    digits.reserve(intLen + fracLen);
    digits.append(s.substr(intStart, intLen));
    digits.append(s.substr(fracStart, fracLen));
    FullInt m = FullInt::Parse(digits);
    if (negative) m = -m;
    result = FullDecimal(std::move(m), (int32_t)scale);
    return ParseStatus::Ok;
}

}  // namespace

FullDecimal FullDecimal::Parse(std::string_view text)
{
    FullDecimal r;
    switch (ParseCore(text, r))
    {
    case ParseStatus::Ok: return r;
    case ParseStatus::Overflow: throw std::overflow_error("FullDecimal: the scale is outside +-" + std::to_string(MaxScale) + ".");
    default: throw std::invalid_argument("FullDecimal: the text is not a decimal number.");
    }
}

bool FullDecimal::TryParse(std::string_view text, FullDecimal& result)
{
    if (ParseCore(text, result) == ParseStatus::Ok) return true;
    result = FullDecimal();
    return false;
}

// ---------------------------------------------------------------- rounding

namespace {

void CheckMode(RoundingMode mode)
{
    if ((unsigned)mode > (unsigned)RoundingMode::Ceiling) throw std::out_of_range("FullDecimal: an unknown rounding mode.");
}

// whether a truncated quotient moves away from zero (half: the dropped part against half a unit)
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
    default: return half > 0 || (half == 0 && odd);
    }
}

}  // namespace

FullDecimal Round(const FullDecimal& value, int32_t decimals, RoundingMode mode)
{
    CheckMode(mode);
    FullDecimal::CheckScale(decimals);
    int32_t s = value.Scale();
    if (decimals == s) return value;
    if (value.IsZero()) return FullDecimal(FullInt(), decimals);
    if (decimals > s)
    {
        FullDecimal::CheckDigits(value.Precision() + ((int64_t)decimals - s));
        return FullDecimal(MultiplyByPow10(value.Mantissa(), (int)((int64_t)decimals - s)), decimals);
    }
    int64_t k = (int64_t)s - decimals;
    if (value.Precision() < k)
    {
        // |m| < 10^(k−1): below half a unit, no power of 10 built
        bool away = RoundAway(mode, value.IsNegative(), -1, false);
        return FullDecimal(away ? (value.IsNegative() ? FullInt(-1) : FullInt(1)) : FullInt(), decimals);
    }
    return FullDecimal(DivideByPow10(value.Mantissa(), (int)k, mode), decimals);
}

FullDecimal RoundToPrecision(const FullDecimal& value, int32_t digits, RoundingMode mode)
{
    CheckMode(mode);
    if (digits < 1) throw std::out_of_range("FullDecimal: digits must be at least 1.");
    int64_t p = value.Precision();
    if (p <= digits) return value;
    int64_t k = p - digits;
    int32_t scale = FullDecimal::CheckScale(value.Scale() - k);
    FullInt q = DivideByPow10(value.Mantissa(), (int)k, mode);
    if (q.GetDecimalDigitCount() > digits)
    {
        FullInt rem;
        q = DivRemByPow10(q, 1, rem);   // a carry to 10^digits: exact
        scale = FullDecimal::CheckScale((int64_t)scale - 1);
    }
    return FullDecimal(std::move(q), scale);
}

// ---------------------------------------------------------------- the integer division

namespace {

void DivRemCore(const FullDecimal& a, const FullDecimal& b, bool wantQuotient, FullDecimal* quotient, FullDecimal& remainder)
{
    if (b.IsZero()) throw std::domain_error("division by zero");
    int32_t sa = a.Scale(), sb = b.Scale(), s = sa > sb ? sa : sb;
    if (FullDecimal::Compare(Abs(a), Abs(b)) < 0)
    {
        // |a| < |b|: the quotient 0, the remainder a at the larger scale (raised, never lowered)
        if (quotient) *quotient = FullDecimal();
        remainder = sa == s ? a : Round(a, s, RoundingMode::Down);
        return;
    }
    FullDecimal::CheckDigits(a.Precision() + (s - sa));
    FullInt ma = sa < s ? MultiplyByPow10(a.Mantissa(), s - sa) : a.Mantissa();
    FullInt mb = sb < s ? MultiplyByPow10(b.Mantissa(), s - sb) : b.Mantissa();
    if (wantQuotient)
    {
        FullInt r;
        FullInt q = DivRem(ma, mb, r);
        *quotient = FullDecimal(std::move(q), 0);
        remainder = FullDecimal(std::move(r), s);
    }
    else
    {
        remainder = FullDecimal(ma % mb, s);
    }
}

}  // namespace

FullDecimal DivRem(const FullDecimal& a, const FullDecimal& b, FullDecimal& remainder)
{
    FullDecimal q;
    DivRemCore(a, b, true, &q, remainder);
    return q;
}

FullDecimal Remainder(const FullDecimal& a, const FullDecimal& b)
{
    FullDecimal r;
    DivRemCore(a, b, false, nullptr, r);
    return r;
}

// ---------------------------------------------------------------- the rounded division

namespace {

// |a| against |b| by their leading digits: a·10^(pb − pa) against b
int CompareLeading(const FullInt& a, int64_t pa, const FullInt& b, int64_t pb)
{
    std::strong_ordering c = pa == pb ? a <=> b : pa > pb ? a <=> MultiplyByPow10(b, (int)(pa - pb)) : MultiplyByPow10(a, (int)(pb - pa)) <=> b;
    return c < 0 ? -1 : c > 0 ? 1 : 0;
}

// from this length of the dividend the quotient comes without the remainder (C# GuardQuotientBits)
constexpr int64_t GuardQuotientBits = 2048;

}  // namespace
namespace detail {
// for the tests: true turns the guard-digit paths of the division and the square root off (per thread)
thread_local bool t_guardOff = false;
void SetGuardOff(bool off) { t_guardOff = off; }
}  // namespace detail
namespace {

// q = floor(n / d) and the remainder against half of d, from two more quotient digits instead of the
// remainder (a quotient alone is cheaper): they decide unless they are 00 or 50 (C# TryGuardQuotient)
bool TryGuardQuotient(const FullInt& n, const FullInt& d, FullInt& q, int& half)
{
    FullInt g;
    q = DivRemByPow10(MultiplyByPow10(n, 2) / d, 2, g);
    int gv = static_cast<int>(g);
    if (gv == 0 || gv == 50) return false;
    half = gv > 50 ? 1 : -1;
    return true;
}

// the general division (C# DivideCore); digits 0: the default path
FullDecimal DivideCore(const FullDecimal& a, const FullDecimal& b, int32_t digits, RoundingMode mode)
{
    if (b.IsZero()) throw std::domain_error("division by zero");
    int64_t ideal = (int64_t)a.Scale() - b.Scale();
    if (a.IsZero()) return FullDecimal(FullInt(), FullDecimal::CheckScale(ideal));
    bool negative = a.IsNegative() != b.IsNegative();
    FullInt ma = Abs(a.Mantissa()), mb = Abs(b.Mantissa());
    int64_t pa = a.Precision(), pb = b.Precision();
    int64_t ea = pa - 1 - a.Scale(), eb = pb - 1 - b.Scale();
    int64_t eq = ea - eb - (CompareLeading(ma, pa, mb, pb) < 0 ? 1 : 0);
    int64_t w = digits > 0 ? digits : std::max<int64_t>(FullDecimal::DefaultDigits, eq + 1);
    if (digits == 0 && w > pa + pb + 64)
    {
        // the default precision raised by the integer digits: an exact quotient of the mantissas at the
        // ideal scale (C# DivideCore)
        FullInt r0;
        FullInt q0 = DivRem(ma, mb, r0);
        if (r0.IsZero() && q0.GetDecimalDigitCount() <= w) return FullDecimal(negative ? -q0 : q0, FullDecimal::CheckScale(ideal));
    }
    FullDecimal::CheckDigits(w);
    int64_t scale = w - 1 - eq;
    int64_t k = scale - ideal;
    FullDecimal::CheckDigits(std::max(pa + std::max<int64_t>(k, 0), pb + std::max<int64_t>(-k, 0)));
    FullInt n = k > 0 ? MultiplyByPow10(ma, (int)k) : ma;
    FullInt d = k < 0 ? MultiplyByPow10(mb, (int)-k) : mb;
    FullInt q, r;
    int half = 0;
    bool exact;
    if (digits > 0 && !detail::t_guardOff && n.GetBitLength() >= GuardQuotientBits && TryGuardQuotient(n, d, q, half))
        exact = false;
    else
    {
        q = DivRem(n, d, r);
        exact = r.IsZero();
        if (!exact)
        {
            auto c = (r << 1) <=> d;
            half = c < 0 ? -1 : c > 0 ? 1 : 0;
        }
    }
    if (!exact)
    {
        if (RoundAway(mode, negative, half, !q.IsEven()))
        {
            q += FullInt(1);
            if ((digits > 0 || scale > 0) && q.GetDecimalDigitCount() > w)
            {
                FullInt rem;
                q = DivRemByPow10(q, 1, rem);
                scale--;
            }
        }
    }
    else
    {
        // exact: the trailing zeros removed toward the ideal scale
        StripZeros(q, scale, ideal);
    }
    return FullDecimal(negative ? -q : q, FullDecimal::CheckScale(scale));
}

// the smaller addend far below the larger one's last kept digit: ±10^x decides alike (C# Sticky)
FullDecimal Sticky(const FullDecimal& small, int64_t esmall, const FullDecimal& big, int64_t ebig, int32_t digits)
{
    int64_t x = std::min(-(int64_t)big.Scale() - 1, ebig - digits - 3);
    if (esmall >= x) return small;
    return FullDecimal(FullInt(small.IsNegative() ? -1 : 1), (int32_t)-x);
}

void CheckDigitsArgument(int32_t digits)
{
    if (digits < 1) throw std::out_of_range("FullDecimal: digits must be at least 1.");
}

}  // namespace

FullDecimal Divide(const FullDecimal& a, const FullDecimal& b) { return DivideCore(a, b, 0, RoundingMode::HalfEven); }

FullDecimal Divide(const FullDecimal& a, const FullDecimal& b, int32_t digits, RoundingMode mode)
{
    CheckMode(mode);
    CheckDigitsArgument(digits);
    return DivideCore(a, b, digits, mode);
}

FullDecimal Add(const FullDecimal& a, const FullDecimal& b, int32_t digits, RoundingMode mode)
{
    CheckMode(mode);
    CheckDigitsArgument(digits);
    if (!a.IsZero() && !b.IsZero())
    {
        int64_t ea = a.Precision() - 1 - a.Scale(), eb = b.Precision() - 1 - b.Scale();
        if (ea > eb) return RoundToPrecision(a + Sticky(b, eb, a, ea, digits), digits, mode);
        if (eb > ea) return RoundToPrecision(Sticky(a, ea, b, eb, digits) + b, digits, mode);
    }
    else if (!a.IsZero() || !b.IsZero())
    {
        // a zero operand: the other at the larger scale, whose extra zeros are rounded away unbuilt
        const FullDecimal& o = a.IsZero() ? b : a;
        int64_t s = std::max(a.Scale(), b.Scale());
        if (o.Precision() + (s - o.Scale()) > digits)
        {
            if (o.Precision() > digits) return RoundToPrecision(o, digits, mode);
            int pad = digits - (int)o.Precision();
            return pad == 0 ? o : FullDecimal(MultiplyByPow10(o.Mantissa(), pad), FullDecimal::CheckScale((int64_t)o.Scale() + pad));
        }
    }
    return RoundToPrecision(a + b, digits, mode);
}

FullDecimal Subtract(const FullDecimal& a, const FullDecimal& b, int32_t digits, RoundingMode mode) { return Add(a, -b, digits, mode); }

FullDecimal Multiply(const FullDecimal& a, const FullDecimal& b, int32_t digits, RoundingMode mode)
{
    CheckMode(mode);
    CheckDigitsArgument(digits);
    return RoundToPrecision(a * b, digits, mode);
}

// ---------------------------------------------------------------- conversions

FullInt FullDecimal::TruncatedInteger() const
{
    if (scale_ == 0) return mantissa_;
    if (scale_ < 0)
    {
        if (IsZero()) return FullInt();
        CheckDigits(Precision() - (int64_t)scale_);
        return MultiplyByPow10(mantissa_, -scale_);
    }
    if (Precision() <= scale_) return FullInt();
    FullInt rem;
    return DivRemByPow10(mantissa_, scale_, rem);
}

namespace {

// |value| rounded to `precision` bits (smallest normal exponent minNormal, subnormals below):
// mantissa · 2^exponent; `infinite` beyond the range (C# ToBinary)
void ToBinary(const FullDecimal& value, int precision, int minNormal, uint64_t& mantissa, int& exponent, bool& infinite)
{
    mantissa = 0;
    exponent = 0;
    infinite = false;
    int maxExponent = -minNormal + 1;
    int minSubnormal = minNormal - (precision - 1);
    int32_t s = value.Scale();
    int64_t adjusted = value.Precision() - 1 - s;
    if (adjusted > (maxExponent + 1) * 0.30103 + 1) { infinite = true; return; }
    if (adjusted < (minSubnormal - 2) * 0.30103 - 1) return;

    FullInt m = Abs(value.Mantissa());
    FullInt q;
    int t = 0;
    bool sticky = false;
    if (s <= 0)
    {
        q = s == 0 ? m : MultiplyByPow10(m, -s);
    }
    else
    {
        FullInt p = MultiplyByPow10(FullInt(1), s);
        int64_t tl = p.GetBitLength() - m.GetBitLength() + precision + 66;
        t = (int)(tl > 0 ? tl : 0);
        FullInt r;
        q = DivRem(m << t, p, r);
        sticky = !r.IsZero();
    }
    int64_t len = q.GetBitLength();
    int64_t lead = len - 1 - t;
    if (lead > maxExponent) { infinite = true; return; }
    int64_t drop = lead >= minNormal ? len - precision : (int64_t)t + minSubnormal;
    if (drop <= 0)
    {
        mantissa = static_cast<uint64_t>(q);
        exponent = -t;
        return;
    }
    bool half = false, below = true;
    uint64_t kept = 0;
    if (drop <= len)
    {
        kept = drop == len ? 0 : static_cast<uint64_t>(q >> (int)drop);
        FullInt upper = q >> (int)(drop - 1);
        half = !upper.IsEven();
        below = sticky || !((upper << (int)(drop - 1)) == q);
    }
    bool up = half && (below || (kept & 1) != 0);
    mantissa = kept + (up ? 1 : 0);
    exponent = (int)(drop - t);
    if (mantissa == (uint64_t(1) << precision)) { mantissa >>= 1; exponent++; }
    if (mantissa != 0 && 64 - std::countl_zero(mantissa) - 1 + exponent > maxExponent) infinite = true;
}

}  // namespace

FullDecimal::operator double() const
{
    if (IsZero()) return 0.0;
    uint64_t mantissa;
    int exponent;
    bool infinite;
    ToBinary(*this, 53, -1022, mantissa, exponent, infinite);
    uint64_t bits = 0;
    if (infinite) bits = 0x7FF0000000000000ull;
    else if (mantissa != 0)
    {
        int len = 64 - std::countl_zero(mantissa);
        int lead = len - 1 + exponent;
        if (lead >= -1022) bits = ((uint64_t)(lead + 1023) << 52) | ((mantissa << (53 - len)) & 0xFFFFFFFFFFFFFull);
        else bits = mantissa << (exponent + 1074);
    }
    if (IsNegative()) bits |= uint64_t(1) << 63;
    return std::bit_cast<double>(bits);
}

FullDecimal::operator float() const
{
    if (IsZero()) return 0.0f;
    uint64_t mantissa;
    int exponent;
    bool infinite;
    ToBinary(*this, 24, -126, mantissa, exponent, infinite);
    uint32_t bits = 0;
    if (infinite) bits = 0x7F800000u;
    else if (mantissa != 0)
    {
        int len = 64 - std::countl_zero(mantissa);
        int lead = len - 1 + exponent;
        if (lead >= -126) bits = ((uint32_t)(lead + 127) << 23) | ((uint32_t)(mantissa << (24 - len)) & 0x7FFFFFu);
        else bits = (uint32_t)(mantissa << (exponent + 149));
    }
    if (IsNegative()) bits |= 1u << 31;
    return std::bit_cast<float>(bits);
}

namespace {

// the shortest digits d (no trailing zeros) with the leading digit at 10^e: below 10^17 (10^9 for a
// float) an integer is written out (scale 0), otherwise the digits keep their scale (C# ScaleOfShortest)
FullDecimal ScaleOfShortest(const FullDecimal& c, bool single)
{
    FullDecimal d = c.StripTrailingZeros();
    int64_t n = d.Precision(), e = n - 1 - d.Scale();
    int limit = single ? 9 : 17;
    if (e >= 0 && e < limit && d.Scale() < 0) return FullDecimal(MultiplyByPow10(d.Mantissa(), -d.Scale()), 0);
    return d;
}

// the fewest significant digits that convert back, the closest of them (C# ShortestRoundTrip): the exact
// value rounded to n digits, a neighbour tried, checked by the correctly rounded conversion; no
// std::to_chars (libc++ has it for floating point from macOS 13.3 only)
FullDecimal ShortestRoundTrip(double value, bool single)
{
    if (value == 0) return FullDecimal();
    FullDecimal exact = FullDecimal::FromDoubleExact(value);
    auto back = [&](const FullDecimal& x) { return single ? (float)x == (float)value : (double)x == value; };
    for (int n = 1; n <= 17; n++)
    {
        FullDecimal c = RoundToPrecision(exact, n, RoundingMode::HalfEven);
        if (back(c)) return ScaleOfShortest(c, single);
        FullDecimal step(FullInt(1), c.Scale());
        if (back(c + step)) return ScaleOfShortest(c + step, single);
        if (back(c - step)) return ScaleOfShortest(c - step, single);
    }
    return exact;
}

}  // namespace

FullDecimal FullDecimal::FromDouble(double value)
{
    if (!std::isfinite(value)) throw std::overflow_error("FullDecimal: NaN and the infinities have no decimal value.");
    return ShortestRoundTrip(value, false);
}

FullDecimal FullDecimal::FromFloat(float value)
{
    if (!std::isfinite(value)) throw std::overflow_error("FullDecimal: NaN and the infinities have no decimal value.");
    return ShortestRoundTrip(value, true);
}

FullDecimal FullDecimal::FromDoubleExact(double value)
{
    if (!std::isfinite(value)) throw std::overflow_error("FullDecimal: NaN and the infinities have no decimal value.");
    uint64_t bits = std::bit_cast<uint64_t>(value);
    bool negative = (bits >> 63) != 0;
    int e = (int)((bits >> 52) & 0x7FF);
    uint64_t m = bits & 0xFFFFFFFFFFFFFull;
    if (e == 0) e = 1; else m |= uint64_t(1) << 52;
    if (m == 0) return FullDecimal();
    e -= 1075;
    int tz = std::countr_zero(m);
    m >>= tz;
    e += tz;
    FullInt f(m);
    if (e >= 0)
    {
        f = f << e;
        return FullDecimal(negative ? -f : f, 0);
    }
    f = f * Pow(FullInt(5), -e);
    return FullDecimal(negative ? -f : f, -e);
}

std::ostream& operator<<(std::ostream& os, const FullDecimal& value) { return os << value.ToString(); }

// ---------------------------------------------------------------- roots and the integer power (C# FullDecimal.Roots.cs)

namespace {

int64_t FloorDiv(int64_t a, int64_t b) { return a >= 0 ? a / b : -((-a + b - 1) / b); }
int64_t CeilDiv(int64_t a, int64_t b) { return a >= 0 ? (a + b - 1) / b : -(-a / b); }

FullInt RootRem(const FullInt& value, int n, FullInt& remainder)
{
    return n == 2 ? IntegerSqrtRem(value, remainder) : IntegerRootRem(value, n, remainder);
}

// the default path's exact root, if any (C# TryExactRoot): n divides the scale of the value without
// trailing zeros; the root moves toward the ideal scale with zeros within max(w, its digits) digits
bool TryExactRoot(const FullInt& m, int64_t s, int n, int64_t w, int64_t ideal, bool negative, FullDecimal& result)
{
    FullInt m0 = m;
    int64_t s0 = s;
    StripZeros(m0, s0, INT64_MIN / 2);
    if (s0 % n != 0) return false;
    FullInt rem;
    FullInt r0 = RootRem(m0, n, rem);
    if (!rem.IsZero()) return false;
    int64_t sr = s0 / n, k = r0.GetDecimalDigitCount();
    int64_t pad = std::min(ideal - sr, std::max(w, k) - k);
    if (pad > 0)
    {
        r0 = MultiplyByPow10(r0, (int)pad);
        sr += pad;
    }
    result = FullDecimal(negative ? -r0 : r0, FullDecimal::CheckScale(sr));
    return true;
}

// the explicit path's exact root for a large degree (C# TryExactRootExplicit)
bool TryExactRootExplicit(const FullInt& m, int64_t s, int n, int32_t digits, RoundingMode mode, int64_t ideal, bool negative, FullDecimal& result)
{
    FullInt m0 = m;
    int64_t s0 = s;
    StripZeros(m0, s0, INT64_MIN / 2);
    if (s0 % n != 0) return false;
    FullInt rem;
    FullInt r0 = RootRem(m0, n, rem);
    if (!rem.IsZero()) return false;
    int64_t sr = s0 / n, k = r0.GetDecimalDigitCount();
    if (k > digits)
    {
        result = RoundToPrecision(FullDecimal(negative ? -r0 : r0, FullDecimal::CheckScale(sr)), digits, mode);
        return true;
    }
    int64_t pad = std::min<int64_t>(ideal - sr, digits - k);
    if (pad > 0)
    {
        r0 = MultiplyByPow10(r0, (int)pad);
        sr += pad;
    }
    result = FullDecimal(negative ? -r0 : r0, FullDecimal::CheckScale(sr));
    return true;
}

FullDecimal RootByLog(const FullDecimal& ax, int n, int32_t digits, RoundingMode mode, bool negative);

// from this many digits of the root the square root comes without the remainder (C# GuardRootDigits)
constexpr int64_t GuardRootDigits = 600;

// the explicit square root from floor(sqrt(m 10^(e+2))): two guard digits instead of the remainder
// (an integer root alone is cheaper); they decide unless they are 00 or 50 with nothing cut off
// (C# TryGuardSqrt)
bool TryGuardSqrt(const FullInt& m, int64_t e, int64_t t, int32_t digits, RoundingMode mode, bool negative, FullDecimal& result)
{
    int64_t e2 = e + 2;
    FullInt N;
    bool sticky = false;
    if (e2 >= 0)
    {
        FullDecimal::CheckDigits(m.GetDecimalDigitCount() + e2);
        N = MultiplyByPow10(m, (int)e2);
    }
    else
    {
        FullInt tail;
        N = DivRemByPow10(m, (int)-e2, tail);
        sticky = !tail.IsZero();
    }
    FullInt g;
    FullInt q1 = DivRemByPow10(IntegerSqrt(N), 2, g);
    int gv = static_cast<int>(g);
    if (!sticky && (gv == 0 || gv == 50)) return false;
    int half = gv > 50 ? 1 : gv < 50 ? -1 : 1;   // 50 here only with a cut-off tail: above half
    int64_t scale = t - 1;
    if (RoundAway(mode, negative, half, !q1.IsEven()))
    {
        q1 += FullInt(1);
        if (q1.GetDecimalDigitCount() > digits)
        {
            FullInt rem;
            q1 = DivRemByPow10(q1, 1, rem);
            scale--;
        }
    }
    result = FullDecimal(negative ? -q1 : q1, FullDecimal::CheckScale(scale));
    return true;
}

// the n-th root (C# RootCore); digits 0: the default path. q = floor(root · 10^t) with one guard digit:
// that digit and the remainder decide the rounding, no tie ambiguity.
FullDecimal RootCore(const FullDecimal& x, int n, int32_t digits, RoundingMode mode)
{
    if (n < 1) throw std::out_of_range("FullDecimal: the degree must be positive.");
    bool negative = x.IsNegative();
    if (negative && (n & 1) == 0) throw std::out_of_range("FullDecimal: an even root of a negative value.");
    int64_t s = x.Scale();
    int64_t ideal = CeilDiv(s, n);
    if (x.IsZero()) return FullDecimal(FullInt(), FullDecimal::CheckScale(ideal));
    FullInt m = Abs(x.Mantissa());
    int64_t d = x.Precision();
    int64_t ar = FloorDiv(d - 1 - s, n);
    int64_t w = digits > 0 ? digits : std::max<int64_t>(FullDecimal::DefaultDigits, ar + 1);
    FullDecimal exact;
    if (digits == 0 && n * (w + 1) > 2 * d + 64 && TryExactRoot(m, s, n, w, ideal, negative, exact)) return exact;
    // a large degree: the integer root below would take n·w digits; an inexact root comes from
    // e^(ln|x| / n) instead (C# RootByLog)
    if ((int64_t)n * (w + 1) > 4 * (d + w) + 4096)
    {
        if (digits > 0 && TryExactRootExplicit(m, s, n, digits, mode, ideal, negative, exact)) return exact;
        return RootByLog(Abs(x), n, (int32_t)w, digits == 0 ? RoundingMode::HalfEven : mode, negative);
    }
    FullDecimal::CheckDigits(w + 1);
    int64_t t = w - ar;
    int64_t e = n * t - s;
    FullDecimal guarded;
    if (n == 2 && digits > 0 && !detail::t_guardOff && d + e >= 2 * GuardRootDigits && TryGuardSqrt(m, e, t, digits, mode, negative, guarded)) return guarded;
    FullInt N;
    bool sticky = false;
    if (e >= 0)
    {
        FullDecimal::CheckDigits(d + e);
        N = MultiplyByPow10(m, (int)e);
    }
    else
    {
        FullInt tail;
        N = DivRemByPow10(m, (int)-e, tail);
        sticky = !tail.IsZero();
    }
    FullInt r;
    FullInt q = RootRem(N, n, r);
    bool inexact = sticky || !r.IsZero();
    FullInt guard;
    FullInt q1 = DivRemByPow10(q, 1, guard);
    int last = static_cast<int>(guard);
    int64_t scale = t - 1;
    if (!inexact && (last == 0 || digits == 0))
    {
        if (last != 0) return FullDecimal(negative ? -q : q, FullDecimal::CheckScale(t));
        if (scale > ideal) StripZeros(q1, scale, ideal);
        return FullDecimal(negative ? -q1 : q1, FullDecimal::CheckScale(scale));
    }
    if (digits == 0 && e < 0 && TryExactRoot(m, s, n, w, ideal, negative, exact)) return exact;
    int half = last > 5 ? 1 : last < 5 ? -1 : inexact ? 1 : 0;
    if (RoundAway(mode, negative, half, !q1.IsEven()))
    {
        q1 += FullInt(1);
        if ((digits > 0 || scale > 0) && q1.GetDecimalDigitCount() > w)
        {
            FullInt rem;
            q1 = DivRemByPow10(q1, 1, rem);
            scale--;
        }
    }
    return FullDecimal(negative ? -q1 : q1, FullDecimal::CheckScale(scale));
}

void CheckRootArguments(int32_t digits, RoundingMode mode)
{
    CheckMode(mode);
    if (digits < 1) throw std::out_of_range("FullDecimal: digits must be at least 1.");
}

// exact x^n, n >= 0 (up to 2^31)
FullDecimal PowExact(const FullDecimal& x, int64_t n)
{
    if (n == 0) return FullDecimal(1);
    if (n == 1) return x;
    int32_t scale = FullDecimal::CheckScale(n * x.Scale());
    if (x.IsZero()) return FullDecimal(FullInt(), scale);
    bool negative = x.IsNegative() && (n & 1) != 0;
    if (x.Precision() == 1 && Abs(x.Mantissa()).IsOne()) return FullDecimal(FullInt(negative ? -1 : 1), scale);
    FullDecimal::CheckDigits(x.Precision() * n);
    FullInt p = Pow(Abs(x.Mantissa()), (int)n);   // |m| >= 2: n < 2^31 here
    return FullDecimal(negative ? -p : p, scale);
}

}  // namespace

FullDecimal Sqrt(const FullDecimal& value) { return RootCore(value, 2, 0, RoundingMode::HalfEven); }
FullDecimal Sqrt(const FullDecimal& value, int32_t digits, RoundingMode mode)
{
    CheckRootArguments(digits, mode);
    return RootCore(value, 2, digits, mode);
}
FullDecimal Cbrt(const FullDecimal& value) { return RootCore(value, 3, 0, RoundingMode::HalfEven); }
FullDecimal Cbrt(const FullDecimal& value, int32_t digits, RoundingMode mode)
{
    CheckRootArguments(digits, mode);
    return RootCore(value, 3, digits, mode);
}
FullDecimal RootN(const FullDecimal& value, int32_t degree) { return RootCore(value, degree, 0, RoundingMode::HalfEven); }
FullDecimal RootN(const FullDecimal& value, int32_t degree, int32_t digits, RoundingMode mode)
{
    CheckRootArguments(digits, mode);
    return RootCore(value, degree, digits, mode);
}

FullDecimal Pow(const FullDecimal& value, int32_t exponent)
{
    if (exponent >= 0) return PowExact(value, exponent);
    if (value.IsZero()) throw std::domain_error("division by zero");
    return DivideCore(FullDecimal(1), PowExact(value, -(int64_t)exponent), 0, RoundingMode::HalfEven);
}

FullDecimal Pow(const FullDecimal& value, int32_t exponent, int32_t digits, RoundingMode mode)
{
    CheckRootArguments(digits, mode);
    if (exponent >= 0) return RoundToPrecision(PowExact(value, exponent), digits, mode);
    if (value.IsZero()) throw std::domain_error("division by zero");
    return DivideCore(FullDecimal(1), PowExact(value, -(int64_t)exponent), digits, mode);
}

// ---------------------------------------------------------------- Exp, the logarithms, the fractional power (C# FullDecimal.Functions.cs)
//
// Correctly rounded by Ziv's strategy: an approximation in binary fixed point (an integer A at scale B
// stands for A * 2^-B) with a proven error bound E, rounded when the whole interval rounds alike, else
// again with more bits. C# and C++ may take different turns and still agree bit for bit.

namespace {

constexpr int32_t MaxFunctionDigits = 500000000;

void CheckFunctionArguments(int32_t digits, RoundingMode mode)
{
    CheckMode(mode);
    if (digits < 1) throw std::out_of_range("FullDecimal: digits must be at least 1.");
    if (digits > MaxFunctionDigits)
        throw std::overflow_error("FullDecimal: " + std::to_string(digits) + " digits asked of a function, above the functions' limit of " + std::to_string(MaxFunctionDigits) + ".");
}

int64_t StartBits(int32_t digits) { return 10LL * digits / 3 + 24; }

// the working precision of any function stays below this (C# MaxWorkBits)
constexpr int64_t MaxWorkBits = 1900000000;

void CheckBits(int64_t bits)
{
    if (bits > MaxWorkBits) throw std::overflow_error("FullDecimal: the function would need a working precision above the resource limit.");
}

// Ziv's next precision; undecided at 4x the start precision (+ 8192 bits): an unrecognized exact case,
// std::overflow_error instead of growing forever (C# NextBits)
int64_t NextBits(int64_t bits, int32_t digits)
{
    int64_t next = bits + bits / 2 + 32;
    if (next > std::min<int64_t>(MaxWorkBits, 4 * StartBits(digits) + 8192))
        throw std::overflow_error("FullDecimal: the rounding could not be decided within the working precision limit.");
    return next;
}

int BitLength64(int64_t v)
{
    int n = 0;
    for (uint64_t u = (uint64_t)v; u != 0; u >>= 1) n++;
    return n;
}

FullInt One() { return FullInt(1); }

// value * 2^(to - from), floor (exact when to >= from)
FullInt Rescale(const FullInt& v, int64_t from, int64_t to)
{
    return to >= from ? v << (int)(to - from) : v >> (int)(from - to);
}

// ceil(e * 2^(to - from)) for e >= 0
FullInt RescaleUp(const FullInt& e, int64_t from, int64_t to)
{
    if (to >= from) return e << (int)(to - from);
    int sh = (int)(from - to);
    FullInt q = e >> sh;
    return (q << sh) == e ? q : q + One();
}

// trunc(x * 2^b): error < 1
FullInt ToFixed(const FullDecimal& x, int64_t b)
{
    CheckBits(b);
    if (x.Scale() < 0) CheckBits(b + (x.Precision() - (int64_t)x.Scale()) * 10 / 3);
    FullInt m = Abs(x.Mantissa());
    int64_t s = x.Scale();
    FullInt rem;
    FullInt f = s >= 0 ? DivRemByPow10(m << (int)b, (int)s, rem) : MultiplyByPow10(m, (int)-s) << (int)b;
    return x.IsNegative() ? -f : f;
}

// trailing zero bits of x > 0
int64_t TrailingZeroBits(const FullInt& x) { return (x & -x).GetBitLength() - 1; }

// ---- ln 2 and ln 10, cached at the largest precision asked so far

struct LogConstantsCache
{
    int64_t bits;
    FullInt ln2, ln10;
};

std::mutex g_logMutex;
std::shared_ptr<const LogConstantsCache> g_logConstants;

// atanh(1/q) * 2^w, within 2.1 units per term
FullInt AtanhInverse(uint64_t q, int64_t w)
{
    FullInt t;
    DivRem(&t, One() << (int)w, q);
    FullInt sum = t, part;
    uint64_t q2 = q * q;
    for (uint64_t k = 3;; k += 2)
    {
        DivRem(&t, t, q2);
        if (t.IsZero()) break;
        DivRem(&part, t, k);
        Add(sum, sum, part);
    }
    return sum;
}

// ln 2 = 14 atanh(1/31) + 10 atanh(1/49) + 6 atanh(1/161), ln 10 = 46, 34, 20 of the same
std::shared_ptr<const LogConstantsCache> ComputeLogConstants(int64_t bits)
{
    int64_t w = bits + 2LL * BitLength64(bits) + 16;
    FullInt a = AtanhInverse(31, w), b = AtanhInverse(49, w), c = AtanhInverse(161, w);
    int sh = (int)(w - bits);
    auto r = std::make_shared<LogConstantsCache>();
    r->bits = bits;
    r->ln2 = (a * FullInt(14) + b * FullInt(10) + c * FullInt(6)) >> sh;
    r->ln10 = (a * FullInt(46) + b * FullInt(34) + c * FullInt(20)) >> sh;
    return r;
}

// ln2 * 2^bits and ln10 * 2^bits, each within 2 units
void LogConstants(int64_t bits, FullInt* ln2, FullInt* ln10)
{
    std::shared_ptr<const LogConstantsCache> c;
    {
        std::lock_guard<std::mutex> lock(g_logMutex);
        c = g_logConstants;
    }
    if (!c || c->bits < bits)
    {
        c = ComputeLogConstants(std::max<int64_t>(bits, c ? c->bits * 2 : 512));
        std::lock_guard<std::mutex> lock(g_logMutex);
        if (!g_logConstants || g_logConstants->bits < c->bits) g_logConstants = c;
    }
    int shift = (int)(c->bits - bits);
    if (ln2) *ln2 = c->ln2 >> shift;
    if (ln10) *ln10 = c->ln10 >> shift;
}

// ---- rounding an interval

// floor(a * 10^t / 2^b) for a >= 0
FullInt FloorScaled(const FullInt& a, int64_t b, int64_t t)
{
    FullInt n = a;
    if (t > 0) n = MultiplyByPow10(n, (int)t);
    if (b > 0) n = n >> (int)b;
    else if (b < 0) n = n << (int)-b;
    if (t < 0)
    {
        FullInt rem;
        n = DivRemByPow10(n, (int)-t, rem);
    }
    return n;
}

int64_t FloorDiv64(int64_t a, int64_t b) { return a >= 0 ? a / b : -((-a + b - 1) / b); }

// floor(log10(a * 2^-b)) for a > 0
int64_t AdjustedExponent(const FullInt& a, int64_t b)
{
    int64_t est = FloorDiv64((a.GetBitLength() - 1 - b) * 30103, 100000);
    while (true)
    {
        FullInt v = FloorScaled(a, b, -est);
        if (v.IsZero()) { est--; continue; }
        if (v.GetDecimalDigitCount() > 1) { est++; continue; }
        return est;
    }
}

// the true value in [(a - e) * 2^-b, (a + e) * 2^-b] * 10^tenPower is neither a decimal nor a
// midpoint: rounded to exactly `digits` digits when the interval lies in one half unit
bool TryRoundInterval(const FullInt& a, const FullInt& e, int64_t b, int32_t digits, RoundingMode mode, int64_t tenPower, FullDecimal& result)
{
    FullInt lo = a - e, hi = a + e;
    if (lo.Sign() <= 0 && hi.Sign() >= 0) return false;
    bool negative = hi.Sign() < 0;
    if (negative)
    {
        FullInt t = -hi;
        hi = -lo;
        lo = t;
    }
    int64_t t10 = digits - 1 - AdjustedExponent(lo, b);
    FullInt hl = FloorScaled(lo << 1, b, t10), hh = FloorScaled(hi << 1, b, t10);
    if (hl != hh) return false;
    FullInt q = hl >> 1;
    int half = hl.IsEven() ? -1 : 1;
    if (RoundAway(mode, negative, half, !q.IsEven()))
    {
        q += One();
        if (q.GetDecimalDigitCount() > digits)
        {
            FullInt rem;
            q = DivRemByPow10(q, 1, rem);
            t10--;
        }
    }
    result = FullDecimal(negative ? -q : q, FullDecimal::CheckScale(t10 - tenPower));
    return true;
}

// ---- e^z

// ---- e^r by the bit-burst method (C# Series/BitBurst.cs): r divided by 2^h, cut into pieces of
// doubling length, Taylor's series of each piece p/2^q by binary splitting
//   leaf n: P = p, Q = n, T = p; merged P = P1 P2, Q = Q1 Q2, T = T1 Q2 2^(q c2) + P1 T2;
//   sum_{n=1..N} t_n = T / (Q 2^(q N)); the pieces multiplied, the product squared h times
constexpr int BurstFirstBits = 16;
constexpr int BurstHalvings = 16;              // measured (stage 11b)
constexpr int64_t ExpBurstBits = 6000;         // about 1800 digits: the measured crossover with Taylor

void BurstSplit(int64_t a, int64_t b, const FullInt& p, int q, bool needP, FullInt& pp, FullInt& qq, FullInt& t, int64_t& count)
{
    if (b - a == 1)
    {
        pp = p;
        qq = FullInt(a);
        t = p;
        count = 1;
        return;
    }
    int64_t m = (a + b) / 2;
    FullInt p1, q1, t1, p2, q2, t2;
    int64_t c1, c2;
    BurstSplit(a, m, p, q, true, p1, q1, t1, c1);
    BurstSplit(m, b, p, q, needP, p2, q2, t2, c2);
    pp = needP ? p1 * p2 : FullInt();
    qq = q1 * q2;
    t = ((t1 * q2) << (int)((int64_t)q * c2)) + p1 * t2;
    count = c1 + c2;
}

// e^(p 2^-q) 2^W within 1.1 units, log2 |p 2^-q| <= log2Bound <= log2 1.2
FullInt BurstPiece(const FullInt& p, int q, int W, double log2Bound)
{
    FullInt one = One() << W;
    if (p.IsZero()) return one;
    double lt = 0;
    int64_t n = 0;
    while (true)
    {
        n++;
        lt += log2Bound - std::log2((double)n);
        if (lt < -(W + 6) && n >= 2) break;
    }
    int64_t terms = std::max<int64_t>(1, n - 1);
    FullInt pp, qq, t;
    int64_t count;
    BurstSplit(1, terms + 1, p, q, false, pp, qq, t, count);
    FullInt den = qq << (int)((int64_t)q * count);
    return one + (t << W) / den;
}

// e^r 2^w for r = R 2^-b, |r| <= 1.2; error <= err units of 2^-w
FullInt BurstExp(const FullInt& r, int64_t b, int64_t w, int64_t& err)
{
    const int halvings = BurstHalvings;
    int W = (int)w;
    int64_t bb = b + halvings;
    FullInt acc;
    err = 0;
    bool first = true;
    int64_t done = halvings, size = BurstFirstBits;
    FullInt rest = r;
    while (true)
    {
        int64_t cut = std::min(done + size, bb);
        FullInt p, remainder;
        if (cut < bb)
        {
            int sh = (int)(bb - cut);
            p = rest >> sh;
            remainder = rest - (p << sh);
        }
        else
        {
            p = rest;
        }
        double log2Bound = first ? std::log2(1.2) - halvings : -(double)done;
        FullInt e = BurstPiece(p, (int)cut, W, log2Bound);
        if (first)
        {
            acc = e;
            err = 2;
            first = false;
        }
        else
        {
            acc = (acc * e) >> W;
            err = err + (err >> 6) + 1 + 4 + 1;
        }
        if (remainder.IsZero() || cut >= bb) break;
        rest = remainder;
        size = cut - halvings;
        done = cut;
    }
    for (int i = 0; i < halvings; i++)
    {
        int64_t m = static_cast<int64_t>(acc >> (W - 8));
        acc = (acc * acc) >> W;
        err = ((2 * err * (m + 1)) >> 8) + 1 + 2;
    }
    return acc;
}

// ---- cos and sin by the bit-burst method (C# BitBurst.SinCos)

constexpr int BurstTrigHalvings = 8;          // measured (stage 11b)

// sum_(n=a..b-1) prod_(k=a..n) num / ((2k)(2k+1) 2^s) = T / (Q 2^(s count))
void BurstSinSplit(int64_t a, int64_t b, const FullInt& num, int s, bool needP, FullInt& pp, FullInt& qq, FullInt& t, int64_t& count)
{
    if (b - a == 1)
    {
        pp = num;
        qq = FullInt(2 * a) * FullInt(2 * a + 1);
        t = num;
        count = 1;
        return;
    }
    int64_t m = (a + b) / 2;
    FullInt p1, q1, t1, p2, q2, t2;
    int64_t c1, c2;
    BurstSinSplit(a, m, num, s, true, p1, q1, t1, c1);
    BurstSinSplit(m, b, num, s, needP, p2, q2, t2, c2);
    pp = needP ? p1 * p2 : FullInt();
    qq = q1 * q2;
    t = ((t1 * q2) << (int)(s * c2)) + p1 * t2;
    count = c1 + c2;
}

// cos x * 2^W (within 2.2 units) and sin x * 2^W (within 1.1) for x = p * 2^-q, log2|x| <= log2Bound:
// sin by binary splitting, cos = sqrt(1 - sin^2)
void BurstPieceSinCos(const FullInt& p, int q, int W, double log2Bound, FullInt& cos, FullInt& sin)
{
    FullInt one = One() << W;
    if (p.IsZero())
    {
        cos = one;
        sin = FullInt();
        return;
    }
    FullInt num = -(p * p);
    int s2 = 2 * q;
    double lt = log2Bound;
    int64_t n = 0;
    while (true)
    {
        n++;
        lt += 2 * log2Bound - std::log2((double)(2 * n)) - std::log2((double)(2 * n + 1));
        if (lt < -(W + 6)) break;
    }
    int64_t ns = std::max<int64_t>(1, n - 1);
    FullInt pp, qs, ts;
    int64_t cs;
    BurstSinSplit(1, ns + 1, num, s2, false, pp, qs, ts, cs);
    FullInt denS = qs << (int)(s2 * cs);
    sin = ((p * (denS + ts)) << W) / (denS << q);
    cos = IntegerSqrt((one << W) - sin * sin);
}

// cos r * 2^w and sin r * 2^w for r = R * 2^-b, |r| <= 0.8, each within err units
void BurstSinCos(const FullInt& r, int64_t b, int64_t w, FullInt& cos, FullInt& sin, int64_t& err)
{
    const int halvings = BurstTrigHalvings;
    int W = (int)w;
    int64_t bb = b + halvings;
    FullInt c, s;
    err = 0;
    bool first = true;
    int64_t done = halvings, size = BurstFirstBits;
    FullInt rest = r;
    while (true)
    {
        int64_t cut = std::min(done + size, bb);
        FullInt p, remainder;
        if (cut < bb)
        {
            int sh = (int)(bb - cut);
            p = rest >> sh;
            remainder = rest - (p << sh);
        }
        else
        {
            p = rest;
        }
        double log2Bound = first ? std::log2(0.82) - halvings : -(double)done;
        FullInt ck, sk;
        BurstPieceSinCos(p, (int)cut, W, log2Bound, ck, sk);
        if (first)
        {
            c = ck;
            s = sk;
            err = 3;
            first = false;
        }
        else
        {
            FullInt c2 = (c * ck - s * sk) >> W;
            s = (s * ck + c * sk) >> W;
            c = c2;
            err = err + (err >> 6) + 1 + 4 + 1;
        }
        if (remainder.IsZero() || cut >= bb) break;
        rest = remainder;
        size = cut - halvings;
        done = cut;
    }
    FullInt one = One() << W;
    for (int i = 0; i < halvings; i++)
    {
        FullInt s2 = (s * c) >> (W - 1);
        c = one - ((s * s) >> (W - 1));
        s = s2;
        err = ((err * 233) >> 6) + 3;
    }
    cos = c;
    sin = s;
}

// e^z for z = Z * 2^-bz +- EZ * 2^-bz with about `bits` bits of relative precision:
// e^z in [(P - E) * 2^-W, (P + E) * 2^-W] * 10^K (reduced by K ln10, halved j times, Taylor, squared)
void ExpFixed(const FullInt& z, const FullInt& ez, int64_t bz, int64_t bits, FullInt& p, FullInt& e, int64_t& w, int64_t& k, int burst = -1)
{
    FullInt l64;
    LogConstants(64, nullptr, &l64);
    FullInt az64 = Abs(Rescale(z, bz, 64));
    k = static_cast<int64_t>((az64 + (l64 >> 1)) / l64);
    if (z.IsNegative()) k = -k;
    int64_t ak = k < 0 ? -k : k;
    int64_t b1 = bits + BitLength64(ak) + 8;
    FullInt l10;
    LogConstants(b1, nullptr, &l10);
    FullInt r = Rescale(z, bz, b1) - l10 * FullInt(k);
    FullInt er = RescaleUp(ez, bz, b1) + One() + FullInt(2 * ak);

    bool useBurst = burst == 1 || (burst < 0 && bits >= ExpBurstBits);
    if (useBurst && 3 * b1 < INT32_MAX / 2)
    {
        w = bits + 40;
        int64_t cerr;
        p = BurstExp(r, b1, w, cerr);
        if (er.GetBitLength() > b1 - 24)
        {
            e = p;
            return;
        }
        FullInt magB = (p >> (int)w) + FullInt(2);
        e = FullInt(cerr) + magB * RescaleUp(er * FullInt(2), b1, w) + FullInt(2);
        return;
    }

    // more halvings than terms pay: a term costs a product and a division (C# ExpFixed; stage 11)
    int j = std::max(4, (int)(std::sqrt((double)bits) * 1.2));
    w = bits + 2LL * j + 40;
    int W = (int)w;
    FullInt one = One() << W;
    FullInt y = Rescale(r, b1 + j, w);
    FullInt s = one, t = one;
    int64_t n = 0;
    while (true)
    {
        n++;
        Multiply(t, t, y);
        ShiftRight(t, t, W);
        DivRem(&t, t, (uint64_t)n);
        if (t.IsZero()) break;
        Add(s, s, t);
    }
    for (int i = 0; i < j; i++)
    {
        Multiply(s, s, s);
        ShiftRight(s, s, W);
    }
    p = s;
    if (er.GetBitLength() > b1 - 24)
    {
        e = p;   // the argument is too coarse: no decision
        return;
    }
    FullInt mag = (p >> W) + FullInt(2);
    FullInt comp = (One() << (j + 1)) * FullInt(4 * n + 12);
    FullInt arg = RescaleUp(er * FullInt(2), b1, w);
    e = mag * (comp + arg) + FullInt(2);
}

// ---- ln

const FullDecimal& Half() { static const FullDecimal v(FullInt(5), 1); return v; }
const FullDecimal& Two() { static const FullDecimal v(2); return v; }

bool InNearRange(const FullDecimal& x) { return FullDecimal::Compare(x, Half()) >= 0 && FullDecimal::Compare(x, Two()) < 0; }

bool IsOneValue(const FullDecimal& x) { return x == FullDecimal(1); }

void CheckLogArgument(const FullDecimal& x)
{
    if (x.Sign() <= 0) throw std::out_of_range("FullDecimal: the logarithm of a value that is not positive.");
}

int64_t LnExtraBits(const FullDecimal& x)
{
    if (!InNearRange(x)) return 2;
    FullDecimal d = x - FullDecimal(1);
    int64_t e1 = d.Precision() - 1 - d.Scale();
    return e1 < 0 ? -e1 * 10 / 3 + 4 : 2;
}

// ln y for y = Y * 2^-W in [0.5, 2), Y within 1 unit (C# LnCore): j square roots (not near 1), then
// 2^(j+1) atanh((y - 1)/(y + 1)), the series on |z|
void LnNewton(const FullInt& y, int W, int newton, FullInt& a, FullInt& e);

// the Newton path on the bit-burst exp from this many bits (C# LnNewtonBits); below it the series
constexpr int64_t LnNewtonBits = 6000;

// newton: -1 by the threshold, 0 the series, 1 Newton (the tests compare both)
void LnCore(FullInt y, int W, int jdef, FullInt& a, FullInt& e, int newton = -1)
{
    if (newton == 1 || (newton < 0 && W >= LnNewtonBits))
    {
        LnNewton(y, W, newton, a, e);
        return;
    }
    FullInt one = One() << W;
    int j = (Abs(y - one) >> (W - 8)).IsZero() ? 0 : jdef;
    for (int i = 0; i < j; i++) y = IntegerSqrt(y << W);
    FullInt num = y - one;
    bool negative = num.IsNegative();
    FullInt z = (Abs(num) << W) / (y + one);
    FullInt z2 = (z * z) >> W;
    FullInt sum = z, term = z, part;
    int64_t n = 1;
    for (uint64_t i = 3;; i += 2)
    {
        Multiply(term, term, z2);
        ShiftRight(term, term, W);
        if (term.IsZero()) break;
        DivRem(&part, term, i);
        Add(sum, sum, part);
        n++;
    }
    if (negative) sum = -sum;
    a = sum << (j + 1);
    e = FullInt(2 * n + 8) << (j + 1);
}

// ln y for y = Y * 2^-W in [0.5, 2), Y within 1 unit, by one Newton step on e^x = y (C# LnNewton):
// a0 = ln y to about W/2 + 32 bits, ln y ~ a0 + (y e^-a0 - 1)
void LnNewton(const FullInt& y, int W, int newton, FullInt& a, FullInt& e)
{
    int W0 = W / 2 + 32;
    if (W0 >= W - 16)
    {
        LnCore(y, W, std::max(0, (int)(std::sqrt((double)W) * 0.5)), a, e, 0);
        return;
    }
    int sh = W - W0;
    FullInt a0, e0;
    LnCore(y >> sh, W0, std::max(0, (int)(std::sqrt((double)W0) * 0.5)), a0, e0, newton == 1 ? 0 : -1);
    FullInt e0w = (e0 + FullInt(4)) << sh;
    FullInt a0w = a0 << sh;
    int64_t cerr;
    FullInt t = BurstExp(-a0w, W, W, cerr);
    FullInt u = ((y * t) >> W) - (One() << W);
    a = a0w + u;
    e = FullInt(2 * cerr + 4) + ((e0w * e0w) >> (W - 1)) + One();
}

// ln y for y = Y * 2^-W > 0 within EY units (C# LnOfFixed)
void LnOfFixed(const FullInt& y, const FullInt& ey, int64_t w, FullInt& a, FullInt& e)
{
    int W = (int)w;
    FullInt one = One() << W;
    int64_t k = 0;
    FullInt yp = y;
    if (y < (one >> 1) || y >= (one << 1))
    {
        k = y.GetBitLength() - 1 - w;
        yp = k > 0 ? y >> (int)k : y << (int)-k;
    }
    LnCore(yp, W, std::max(0, (int)(std::sqrt((double)w) * 0.5)), a, e);
    e = e + ((ey << W) / (y - ey)) + One();
    if (k != 0)
    {
        FullInt l2;
        LogConstants(w, &l2, nullptr);
        a = a + l2 * FullInt(k);
        e = e + FullInt(2 * (k < 0 ? -k : k));
    }
}

// ln x for x > 0 with about `babs` bits of absolute precision (C# LnFixed)
void LnFixed(const FullDecimal& x, int64_t babs, FullInt& a, FullInt& e, int64_t& w, int newton = -1)
{
    FullInt m = Abs(x.Mantissa());
    int64_t s = x.Scale(), d = x.Precision();
    int64_t bigK = 0, pow10;
    int k = 0;
    if (InNearRange(x))
        pow10 = s;
    else
    {
        bigK = d - 1 - s;
        pow10 = d - 1;
        FullInt rem;
        int64_t lead = d >= 2 ? static_cast<int64_t>(DivRemByPow10(m, (int)(d - 2), rem)) : static_cast<int64_t>(m) * 10;
        k = lead >= 60 ? 3 : lead >= 30 ? 2 : lead >= 15 ? 1 : 0;
    }
    int jdef = std::max(0, (int)(std::sqrt((double)babs) * 0.5));
    int kbits = BitLength64(bigK < 0 ? -bigK : bigK);
    w = babs + jdef + BitLength64(babs) + kbits + 12;
    CheckBits(w + d * 10 / 3);
    int W = (int)w;
    FullInt rem;
    FullInt y = DivRemByPow10(m << (W - k), (int)pow10, rem);
    LnCore(y, W, jdef, a, e, newton);
    if (k != 0 || bigK != 0)
    {
        FullInt l2, l10;
        LogConstants(w, &l2, &l10);
        a = a + l2 * FullInt(k) + l10 * FullInt(bigK);
        e = e + FullInt(2LL * k + 2 * (bigK < 0 ? -bigK : bigK) + 1);
    }
}

FullDecimal ExactInteger(int64_t k, int32_t digits, RoundingMode mode)
{
    FullDecimal v(k);
    return v.Precision() <= digits ? v : RoundToPrecision(v, digits, mode);
}

FullDecimal ExpCore(const FullDecimal& x, int32_t digits, RoundingMode mode, int burst = -1)
{
    if (x.IsZero()) return FullDecimal(1);
    int64_t ax = x.Precision() - 1 - x.Scale();
    if (ax < -(digits + 3LL))
    {
        FullInt p = MultiplyByPow10(One(), digits + 5);
        p = x.IsNegative() ? p - One() : p + One();
        return RoundToPrecision(FullDecimal(p, digits + 5), digits, mode);
    }
    if (ax >= 10) throw std::overflow_error("FullDecimal: Exp of a value this far from zero leaves the scale range.");
    int64_t bits = StartBits(digits);
    while (true)
    {
        int64_t bz = bits + 40;
        FullInt p, e;
        int64_t w, k;
        ExpFixed(ToFixed(x, bz), One(), bz, bits, p, e, w, k, burst);
        FullDecimal r;
        if (TryRoundInterval(p, e, w, digits, mode, k, r)) return r;
        bits = NextBits(bits, digits);
    }
}

FullDecimal LogCore(const FullDecimal& x, int32_t digits, RoundingMode mode, int newton = -1)
{
    CheckLogArgument(x);
    if (IsOneValue(x)) return FullDecimal();
    int64_t bits = StartBits(digits), extra = LnExtraBits(x);
    while (true)
    {
        FullInt a, e;
        int64_t w;
        LnFixed(x, bits + extra, a, e, w, newton);
        FullDecimal r;
        if (TryRoundInterval(a, e, w, digits, mode, 0, r)) return r;
        bits = NextBits(bits, digits);
    }
}

FullDecimal Log10Core(const FullDecimal& x, int32_t digits, RoundingMode mode)
{
    CheckLogArgument(x);
    FullDecimal st = x.StripTrailingZeros();
    if (st.Mantissa().IsOne()) return ExactInteger(-(int64_t)st.Scale(), digits, mode);
    int64_t bits = StartBits(digits), extra = LnExtraBits(x);
    while (true)
    {
        FullInt a, e, l10;
        int64_t w;
        LnFixed(x, bits + extra, a, e, w);
        LogConstants(w, nullptr, &l10);
        int W = (int)w;
        FullInt q = (a << W) / l10;
        FullInt eq = (e + ((Abs(q) >> W) + One()) * FullInt(2)) / FullInt(2) + FullInt(2);
        FullDecimal r;
        if (TryRoundInterval(q, eq, w, digits, mode, 0, r)) return r;
        bits = NextBits(bits, digits);
    }
}

bool TryLog2Exact(const FullDecimal& x, int64_t& k)
{
    FullDecimal st = x.StripTrailingZeros();
    const FullInt& m = st.Mantissa();
    int32_t s = st.Scale();
    if (s == 0 && m.IsPowerOfTwo())
    {
        k = m.GetBitLength() - 1;
        return true;
    }
    if (s > 0 && !m.IsEven() && std::abs(m.GetDecimalDigitCount() - (s * 0.69897000433601880479 + 1)) < 2 && m == Pow(FullInt(5), s))
    {
        k = -s;
        return true;
    }
    return false;
}

FullDecimal Log2Core(const FullDecimal& x, int32_t digits, RoundingMode mode)
{
    CheckLogArgument(x);
    int64_t k;
    if (TryLog2Exact(x, k)) return ExactInteger(k, digits, mode);
    int64_t bits = StartBits(digits), extra = LnExtraBits(x);
    while (true)
    {
        FullInt a, e, l2;
        int64_t w;
        LnFixed(x, bits + extra, a, e, w);
        LogConstants(w, &l2, nullptr);
        int W = (int)w;
        FullInt q = (a << W) / l2;
        FullInt eq = (e + ((Abs(q) >> W) + One()) * FullInt(2)) * FullInt(3) / FullInt(2) + FullInt(2);
        FullDecimal r;
        if (TryRoundInterval(q, eq, w, digits, mode, 0, r)) return r;
        bits = NextBits(bits, digits);
    }
}

bool TryMulLong(int64_t a, int64_t b, int64_t& r)
{
    r = 0;
    if (a == 0 || b == 0) return true;
    if ((a < 0 ? -a : a) > INT64_MAX / (b < 0 ? -b : b)) return false;
    r = a * b;
    return true;
}

// an upper bound of log10(v) for v >= 1 from the top 53 bits
double Log10Upper(const FullInt& v)
{
    int64_t n = v.GetBitLength();
    if (n <= 53) return std::log10((double)static_cast<uint64_t>(v)) + 1e-12;
    double top = (double)static_cast<uint64_t>(v >> (int)(n - 53)) + 1;
    return std::log10(top) + (n - 53) * 0.30102999566398120 + 1e-12;
}

// the exponent of 5 in v > 0, at most max, and v / 5^count by doubling and halving steps (C# Valuation5)
int64_t Valuation5(const FullInt& v, int64_t max, FullInt& rest)
{
    rest = v;
    if (max <= 0 || DivRem(nullptr, v, 5u) != 0) return 0;
    int64_t count = 0, k = 1;
    while (count < max)
    {
        int64_t kk = std::min(k, max - count);
        FullInt p5 = Pow(FullInt(5), (int)kk), rr;
        FullInt qq = DivRem(rest, p5, rr);
        if (rr.IsZero())
        {
            rest = std::move(qq);
            count += kk;
            k = kk * 2;
        }
        else
        {
            if (kk == 1) break;
            k = kk / 2;
        }
    }
    return count;
}

// m * 10^-scale rounded to `digits` digits for a scale outside the range while the rounded value is
// inside: the work moves t places (C# RoundShifted)
FullDecimal RoundShifted(const FullInt& m, int64_t scale, int32_t digits, RoundingMode mode)
{
    int64_t t = scale > FullDecimal::MaxScale ? scale - FullDecimal::MaxScale : scale < -FullDecimal::MaxScale ? scale + FullDecimal::MaxScale : 0;
    FullDecimal r = RoundToPrecision(FullDecimal(m, (int32_t)(scale - t)), digits, mode);
    return t == 0 ? r : FullDecimal(r.Mantissa(), FullDecimal::CheckScale(r.Scale() + t));
}

// Log(x, b) = p/q exactly when x^q = b^p, a finite decimal for q = 2^i 5^j (C# TryExactLog)
bool TryExactLog(const FullDecimal& x, const FullDecimal& b, const FullInt& approx, int64_t w, int32_t digits, RoundingMode mode, FullDecimal& result)
{
    bool negative = approx.IsNegative();
    FullInt num = Abs(approx), den = One() << (int)w;
    FullDecimal xs = x.StripTrailingZeros(), bs = b.StripTrailingZeros();
    FullInt mx = Abs(xs.Mantissa()), mb = Abs(bs.Mantissa());
    double lx = mx.IsOne() ? 0 : Log10Upper(mx), lb = mb.IsOne() ? 0 : Log10Upper(mb);
    int64_t p0 = 0, q0 = 1, p1 = 1, q1 = 0;
    for (int i = 0; i < 64 && !den.IsZero(); i++)
    {
        FullInt aq = num / den;
        if (aq.GetBitLength() > 40) break;
        int64_t ai = static_cast<int64_t>(aq);
        FullInt rest = num - aq * den;
        num = den;
        den = rest;
        // the integer part (i = 0) may be large; later partial quotients only grow q
        if ((i > 0 && ai > (1LL << 21)) || (ai != 0 && q1 > (1LL << 21) / std::max<int64_t>(1, ai))) break;
        int64_t p2 = ai * p1 + p0, q2 = ai * q1 + q0;
        p0 = p1; q0 = q1; p1 = p2; q1 = q2;
        if (q2 > (1LL << 20)) break;
        int64_t qq = q2;
        while (qq % 2 == 0) qq /= 2;
        while (qq % 5 == 0) qq /= 5;
        if (qq != 1 || p2 == 0) continue;
        // the work: the digits of the two mantissa powers (1 for a mantissa 1, as 10^k)
        if (q2 * lx + p2 * lb > 200000) continue;
        int64_t sp = negative ? -p2 : p2;
        // on the mantissas without trailing zeros and the scales (C# TryExactLog)
        int64_t pScale;
        if (!TryMulLong(p2, bs.Scale(), pScale)) continue;
        int64_t qScale = q2 * xs.Scale();
        bool equal = false;
        if (sp >= 0)
            equal = qScale == pScale && (mx.IsOne() ? mb.IsOne() : !mb.IsOne() && Pow(mx, (int)q2) == Pow(mb, (int)sp));
        else
        {
            int64_t e10 = qScale + pScale;
            if (e10 >= 0 && e10 <= 400000)
            {
                FullInt prod = (mx.IsOne() ? One() : Pow(mx, (int)q2)) * (mb.IsOne() ? One() : Pow(mb, (int)p2));
                equal = prod.GetDecimalDigitCount() == e10 + 1 && prod == MultiplyByPow10(One(), (int)e10);
            }
        }
        if (!equal) continue;
        int n2 = 0, n5 = 0;
        for (int64_t t = q2; t % 2 == 0; t /= 2) n2++;
        for (int64_t t = q2; t % 5 == 0; t /= 5) n5++;
        int nd = std::max(n2, n5);
        FullInt mant = FullInt(sp) * (Pow(FullInt(10), nd) / FullInt(q2));
        int64_t sc = nd;
        StripZeros(mant, sc, 0);
        FullDecimal v(mant, (int32_t)sc);
        result = v.Precision() <= digits ? v : RoundToPrecision(v, digits, mode);
        return true;
    }
    return false;
}

FullDecimal LogBaseCore(const FullDecimal& x, const FullDecimal& b, int32_t digits, RoundingMode mode)
{
    CheckLogArgument(x);
    CheckLogArgument(b);
    if (IsOneValue(b)) throw std::out_of_range("FullDecimal: the logarithm to base 1.");
    if (IsOneValue(x)) return FullDecimal();
    if (b == FullDecimal(10)) return Log10Core(x, digits, mode);
    if (b == FullDecimal(2)) return Log2Core(x, digits, mode);
    int64_t bits = StartBits(digits), ex = LnExtraBits(x), eb = LnExtraBits(b);
    for (int round = 0;; round++)
    {
        FullInt a, e, ab, ebb;
        int64_t w, wb;
        LnFixed(x, bits + ex + 8, a, e, w);
        LnFixed(b, bits + eb + 8, ab, ebb, wb);
        if (wb > w) { a = a << (int)(wb - w); e = e << (int)(wb - w); w = wb; }
        else if (w > wb) { ab = ab << (int)(w - wb); ebb = ebb << (int)(w - wb); }
        int W = (int)w;
        FullInt den = Abs(ab) - ebb;
        if (den.Sign() > 0)
        {
            FullInt q = (a << W) / ab;
            FullInt eq = ((e + ((Abs(q) >> W) + One()) * ebb) << W) / den + FullInt(3);
            FullDecimal r;
            if (TryRoundInterval(q, eq, w, digits, mode, 0, r)) return r;
            if (round == 1 && TryExactLog(x, b, q, w, digits, mode, r)) return r;
        }
        bits = NextBits(bits, digits);
    }
}

// ---- Pow with a FullDecimal exponent

RoundingMode NegateMode(RoundingMode mode, bool negative)
{
    if (!negative) return mode;
    return mode == RoundingMode::Floor ? RoundingMode::Ceiling : mode == RoundingMode::Ceiling ? RoundingMode::Floor : mode;
}

// ceil(y * s), clamped just beyond +-MaxScale
int64_t IdealPowScale(const FullDecimal& ys, int64_t s)
{
    FullDecimal v = Ceiling(ys * FullDecimal(s));
    FullInt i = v.Mantissa();
    if (v.Scale() < 0) i = MultiplyByPow10(i, -v.Scale());
    if (i > FullInt(FullDecimal::MaxScale)) return FullDecimal::MaxScale + 1LL;
    if (i < FullInt(-FullDecimal::MaxScale)) return -FullDecimal::MaxScale - 1LL;
    return static_cast<int64_t>(i);
}

// x^y = e^(y ln x) for x > 0, correctly rounded (the exact cases excluded)
FullDecimal NearOne(int32_t digits, RoundingMode mode, bool below);

FullDecimal PowZiv(const FullDecimal& x, const FullDecimal& y, int32_t digits, RoundingMode mode)
{
    int64_t bits = StartBits(digits);
    int64_t ay = y.Precision() - 1 - y.Scale();
    {
        // |z| = |y ln x| from a 64-bit ln x: beyond the scale range, or so small that x^y rounds as 1
        // moved a hair (C# PowZiv)
        FullInt la, le;
        int64_t lw;
        LnFixed(x, 64 + LnExtraBits(x), la, le, lw);
        FullInt lo = Abs(la) - le, hi = Abs(la) + le;
        if (lo.Sign() > 0)
        {
            const double Log2Of10 = 3.3219280948873623;
            double zLow = ay * Log2Of10 + (double)(lo.GetBitLength() - 1 - lw);
            double zHigh = (ay + 1) * Log2Of10 + (double)(hi.GetBitLength() - lw);
            if (zLow > 33.3) throw std::overflow_error("FullDecimal: the power leaves the scale range.");
            if (zHigh < -(digits + 3) * Log2Of10 - 1) return NearOne(digits, mode, y.IsNegative() != la.IsNegative());
        }
    }
    int64_t ybits = ay > 0 ? ay * 10 / 3 + 4 : 2;
    const FullInt& my = y.Mantissa();
    int64_t sy = y.Scale();
    while (true)
    {
        FullInt a, e;
        int64_t w;
        LnFixed(x, bits + ybits + 12, a, e, w);
        FullInt z, ez, rem;
        if (sy >= 0)
        {
            z = DivRemByPow10(a * my, (int)sy, rem);
            ez = DivRemByPow10(e * Abs(my), (int)sy, rem) + FullInt(2);
        }
        else
        {
            z = MultiplyByPow10(a * my, (int)-sy);
            ez = MultiplyByPow10(e * Abs(my), (int)-sy) + One();
        }
        if ((Abs(z) >> (int)w) >= FullInt(10000000000LL)) throw std::overflow_error("FullDecimal: the power leaves the scale range.");
        FullInt p, ep;
        int64_t wp, k;
        ExpFixed(z, ez, w, bits, p, ep, wp, k);
        FullDecimal r;
        if (TryRoundInterval(p, ep, wp, digits, mode, k, r)) return r;
        bits = NextBits(bits, digits);
    }
}

FullDecimal PowLargeIntegral(const FullDecimal& x, const FullDecimal& ys, int32_t digits, RoundingMode mode)
{
    bool negativeExponent = ys.IsNegative();
    if (x.IsZero())
    {
        if (negativeExponent) throw std::domain_error("division by zero");
        if (x.Scale() == 0) return FullDecimal();
        throw std::overflow_error("FullDecimal: the scale of the power leaves the scale range.");
    }
    FullDecimal xs = x.StripTrailingZeros();
    // ys without trailing zeros: odd only at scale 0 with an odd mantissa (10^k is never built)
    bool odd = ys.Scale() == 0 && !ys.Mantissa().IsEven();
    if (Abs(xs.Mantissa()).IsOne())
    {
        if (xs.Scale() != 0) throw std::overflow_error("FullDecimal: the scale of the power leaves the scale range.");
        return x.IsNegative() && odd ? FullDecimal(-1) : FullDecimal(1);
    }
    if (digits == 0) FullDecimal::CheckDigits(INT64_MAX);
    if (x.IsNegative())
    {
        FullDecimal r = PowZiv(Abs(x), ys, digits, NegateMode(mode, odd));
        return odd ? -r : r;
    }
    return PowZiv(x, ys, digits, mode);
}

// an exact power M * 10^-sc: rounded when longer than the precision, otherwise moved toward the ideal
// scale with zeros within the precision (C# FinishExactPow)
FullDecimal FinishExactPow(FullInt mant, int64_t sc, const FullDecimal& ys, int64_t xScale, int32_t digits, RoundingMode mode)
{
    int64_t kd = mant.GetDecimalDigitCount();
    int64_t limit = digits == 0 ? std::max<int64_t>(FullDecimal::DefaultDigits, kd) : digits;
    if (kd > limit) return RoundShifted(mant, sc, digits, mode);
    int64_t ideal = IdealPowScale(ys, xScale);
    int64_t pad = std::min(ideal - sc, limit - kd);
    if (pad > 0)
    {
        mant = MultiplyByPow10(mant, (int)pad);
        sc += pad;
    }
    return FullDecimal(mant, FullDecimal::CheckScale(sc));
}

// x^(a/q) for x = P0 * 2^E2 * 5^E5 exact when P0 is a q-th power and q divides E2 and E5; no power of
// ten is built (C# TryExactPow)
bool TryExactPow(const FullDecimal& x, const FullDecimal& ys, int32_t digits, RoundingMode mode, FullDecimal& result)
{
    const FullInt& my = ys.Mantissa();
    int64_t sy = ys.Scale();
    FullInt amy = Abs(my), tmp;
    int64_t t2 = std::min<int64_t>(sy, TrailingZeroBits(amy));
    int64_t t5 = std::min<int64_t>(sy, Valuation5(amy, sy, tmp));
    int64_t i2 = sy - t2, i5 = sy - t5;
    if (i2 > 62 || i5 > 26) return false;
    int64_t q = 1LL << i2;
    for (int64_t t = 0; t < i5; t++) { if (q > INT64_MAX / 5) return false; q *= 5; }
    FullInt a = (my >> (int)t2) / Pow(FullInt(5), (int)t5);
    if (a.GetBitLength() > 62) return false;
    int64_t al = static_cast<int64_t>(a);
    FullDecimal xs = x.StripTrailingZeros();
    FullInt m0 = Abs(xs.Mantissa());
    int64_t s0 = xs.Scale();
    int64_t v2 = m0.IsEven() ? TrailingZeroBits(m0) : 0;
    FullInt p0 = m0 >> (int)v2;
    int64_t v5 = 0;
    if (v2 == 0) { FullInt r5; v5 = Valuation5(p0, INT64_MAX, r5); p0 = std::move(r5); }
    int64_t bigE2 = v2 - s0, bigE5 = v5 - s0;
    if (bigE2 % q != 0 || bigE5 % q != 0) return false;
    if (!p0.IsOne() && q > p0.GetBitLength()) return false;
    FullInt bigP = p0;
    if (q > 1 && !p0.IsOne())
    {
        FullInt rem;
        FullInt root = IntegerRootRem(p0, (int)q, rem);
        if (!rem.IsZero()) return false;
        bigP = root;
    }
    if (al < 0 && !bigP.IsOne()) return false;
    int64_t e2, e5;
    if (!TryMulLong(bigE2 / q, al, e2) || !TryMulLong(bigE5 / q, al, e5))
        throw std::overflow_error("FullDecimal: the power leaves the scale range.");
    int64_t absA = al < 0 ? -al : al;
    int64_t m = std::min(e2, e5), d2 = e2 - m, d5 = e5 - m;
    double logP = bigP.IsOne() ? 0 : Log10Upper(bigP);
    double lower = std::floor(absA * (bigP.IsOne() ? 0 : (bigP.GetBitLength() - 1) * 0.30102999) + d2 * 0.30102999 + d5 * 0.69897);
    double upper = absA * logP + d2 * 0.30103001 + d5 * 0.69897001 + 2;
    if (digits > 0 && lower > digits + 1) return false;
    if (upper > FullDecimal::ResourceDigits) FullDecimal::CheckDigits(upper >= 9.2e18 ? INT64_MAX : (int64_t)upper);
    if (-(double)m > FullDecimal::MaxScale + upper || -(double)m < -(FullDecimal::MaxScale + upper))
        throw std::overflow_error("FullDecimal: the power leaves the scale range.");
    FullInt mant = bigP.IsOne() ? One() : Pow(bigP, (int)absA);
    CheckBits(d2);
    if (d2 > 0) mant = mant << (int)d2;
    if (d5 > 0) mant = mant * Pow(FullInt(5), (int)d5);
    result = FinishExactPow(std::move(mant), -m, ys, x.Scale(), digits, mode);
    return true;
}

FullDecimal PowCore(const FullDecimal& x, const FullDecimal& y, int32_t digits, RoundingMode mode)
{
    if (y.IsZero()) return FullDecimal(1);
    FullDecimal ys = y.StripTrailingZeros();
    if (ys.Scale() <= 0)
    {
        if (ys.Precision() - ys.Scale() <= 10)
        {
            FullInt n = MultiplyByPow10(ys.Mantissa(), -ys.Scale());
            if (n >= FullInt(INT32_MIN) && n <= FullInt(INT32_MAX))
                return digits == 0 ? Pow(x, static_cast<int32_t>(n)) : Pow(x, static_cast<int32_t>(n), digits, mode);
        }
        return PowLargeIntegral(x, ys, digits, mode);
    }
    if (x.IsZero())
    {
        if (y.IsNegative()) throw std::domain_error("division by zero");
        return FullDecimal(FullInt(), FullDecimal::CheckScale(IdealPowScale(ys, x.Scale())));
    }
    if (x.IsNegative()) throw std::out_of_range("FullDecimal: a negative value to a fractional power.");
    if (IsOneValue(x)) return FinishExactPow(One(), 0, ys, x.Scale(), digits, mode);
    FullDecimal exact;
    if (TryExactPow(x, ys, digits, mode, exact)) return exact;
    return PowZiv(x, ys, digits == 0 ? FullDecimal::DefaultDigits : digits, digits == 0 ? RoundingMode::HalfEven : mode);
}

// |x|^(1/n) = e^(ln|x| / n) by Ziv's loop (the root is inexact here), with the sign (C# RootByLog)
FullDecimal RootByLog(const FullDecimal& ax, int n, int32_t digits, RoundingMode mode, bool negative)
{
    CheckFunctionArguments(digits, mode);
    int64_t bits = StartBits(digits);
    while (true)
    {
        FullInt a, e, p, ep;
        int64_t w, wp, k;
        LnFixed(ax, bits + 12, a, e, w);
        FullInt z = a / FullInt(n), ez = e / FullInt(n) + FullInt(2);
        ExpFixed(z, ez, w, bits, p, ep, wp, k);
        FullDecimal r;
        if (TryRoundInterval(negative ? -p : p, ep, wp, digits, mode, k, r)) return r;
        bits = NextBits(bits, digits);
    }
}

}  // namespace

FullDecimal Exp(const FullDecimal& value) { return ExpCore(value, FullDecimal::DefaultDigits, RoundingMode::HalfEven); }
FullDecimal Exp(const FullDecimal& value, int32_t digits, RoundingMode mode)
{
    CheckFunctionArguments(digits, mode);
    return ExpCore(value, digits, mode);
}
FullDecimal Log(const FullDecimal& value) { return LogCore(value, FullDecimal::DefaultDigits, RoundingMode::HalfEven); }
FullDecimal Log(const FullDecimal& value, int32_t digits, RoundingMode mode)
{
    CheckFunctionArguments(digits, mode);
    return LogCore(value, digits, mode);
}
FullDecimal Log(const FullDecimal& value, const FullDecimal& newBase) { return LogBaseCore(value, newBase, FullDecimal::DefaultDigits, RoundingMode::HalfEven); }
FullDecimal Log(const FullDecimal& value, const FullDecimal& newBase, int32_t digits, RoundingMode mode)
{
    CheckFunctionArguments(digits, mode);
    return LogBaseCore(value, newBase, digits, mode);
}
FullDecimal Log10(const FullDecimal& value) { return Log10Core(value, FullDecimal::DefaultDigits, RoundingMode::HalfEven); }
FullDecimal Log10(const FullDecimal& value, int32_t digits, RoundingMode mode)
{
    CheckFunctionArguments(digits, mode);
    return Log10Core(value, digits, mode);
}
FullDecimal Log2(const FullDecimal& value) { return Log2Core(value, FullDecimal::DefaultDigits, RoundingMode::HalfEven); }
FullDecimal Log2(const FullDecimal& value, int32_t digits, RoundingMode mode)
{
    CheckFunctionArguments(digits, mode);
    return Log2Core(value, digits, mode);
}
FullDecimal Pow(const FullDecimal& value, const FullDecimal& exponent) { return PowCore(value, exponent, 0, RoundingMode::HalfEven); }
FullDecimal Pow(const FullDecimal& value, const FullDecimal& exponent, int32_t digits, RoundingMode mode)
{
    CheckFunctionArguments(digits, mode);
    return PowCore(value, exponent, digits, mode);
}

// ---------------------------------------------------------------- trigonometry, inverse and hyperbolic functions, π and e (C# FullDecimal.Trigonometry.cs)

namespace {

enum class Fn { Sin, Cos, Tan, Asin, Acos, Atan, Sinh, Cosh, Tanh, Asinh, Acosh, Atanh };

std::mutex g_piMutex;
std::shared_ptr<const std::pair<int64_t, FullInt>> g_pi;

// atan(1/q) * 2^w = sum (-1)^k 2^w / ((2k+1) q^(2k+1)), within 2.1 units per term
FullInt AtanInverse(uint64_t q, int64_t w)
{
    FullInt t;
    DivRem(&t, One() << (int)w, q);
    FullInt sum = t, part;
    uint64_t q2 = q * q;
    bool minus = true;
    for (uint64_t k = 3;; k += 2)
    {
        DivRem(&t, t, q2);
        if (t.IsZero()) break;
        DivRem(&part, t, k);
        if (minus) Subtract(sum, sum, part); else Add(sum, sum, part);
        minus = !minus;
    }
    return sum;
}

// pi by the Chudnovsky series and binary splitting (C# Series/Chudnovsky.cs):
//   pi = 426880 sqrt(10005) Q(0, N) / T(0, N); p(k) = -(6k-5)(2k-1)(6k-1), q(k) = k^3 640320^3 / 24,
//   a(k) = 13591409 + 545140134 k; merged P = P1 P2, Q = Q1 Q2, T = T1 Q2 + P1 T2
static void ChudnovskySplit(int64_t a, int64_t b, bool needP, FullInt& p, FullInt& q, FullInt& t)
{
    if (b - a == 1)
    {
        if (a == 0)
        {
            p = FullInt(1);
            q = FullInt(1);
            t = FullInt(13591409);
            return;
        }
        p = -(FullInt(6 * a - 5) * FullInt(2 * a - 1) * FullInt(6 * a - 1));
        q = FullInt(a) * FullInt(a) * FullInt(a) * FullInt(10939058860032000LL);
        t = p * FullInt(13591409 + 545140134 * a);
        return;
    }
    int64_t m = (a + b) / 2;
    FullInt p1, q1, t1, p2, q2, t2;
    ChudnovskySplit(a, m, true, p1, q1, t1);
    ChudnovskySplit(m, b, needP, p2, q2, t2);
    p = needP ? p1 * p2 : FullInt();
    q = q1 * q2;
    t = t1 * q2 + p1 * t2;
}

// pi * 2^w within 2 units (below by at most 2)
FullInt ChudnovskyPiFixed(int64_t w)
{
    const int guard = 32;
    int64_t g = w + guard;
    int64_t terms = (int64_t)(g * 0.30103 / 14.18) + 2;
    FullInt p, q, t;
    ChudnovskySplit(0, terms, false, p, q, t);
    FullInt s = IntegerSqrt(FullInt(10005) << (int)(2 * g));
    FullInt r = s * q * FullInt(426880) / t;
    return r >> guard;
}

// pi * 2^bits within 2 units; cached, the cache at least doubled when it grows
FullInt PiFixed(int64_t bits)
{
    CheckBits(bits);
    std::shared_ptr<const std::pair<int64_t, FullInt>> c;
    {
        std::lock_guard<std::mutex> lock(g_piMutex);
        c = g_pi;
    }
    if (!c || c->first < bits)
    {
        int64_t nb = std::max<int64_t>(bits, std::min<int64_t>(MaxWorkBits, c ? c->first * 2 : 512));
        c = std::make_shared<const std::pair<int64_t, FullInt>>(nb, ChudnovskyPiFixed(nb));
        std::lock_guard<std::mutex> lock(g_piMutex);
        if (!g_pi || g_pi->first < nb) g_pi = c;
    }
    return c->second >> (int)(c->first - bits);
}

// the former pi (Machin-like), for the tests: pi * 2^bits within 2 units
FullInt MachinPiFixed(int64_t bits)
{
    int64_t w = bits + 2LL * BitLength64(bits) + 16;
    FullInt a = AtanInverse(49, w), b = AtanInverse(57, w), cc = AtanInverse(239, w), d = AtanInverse(110443, w);
    return (a * FullInt(48) + b * FullInt(128) - cc * FullInt(20) + d * FullInt(48)) >> (int)(w - bits);
}

FullDecimal PiCore(int32_t digits, RoundingMode mode, int halve, bool negative = false)
{
    int64_t bits = StartBits(digits);
    while (true)
    {
        FullInt p = PiFixed(bits);
        FullDecimal r;
        if (TryRoundInterval(negative ? -p : p, FullInt(2), bits + halve, digits, mode, 0, r)) return r;
        bits = NextBits(bits, digits);
    }
}

FullDecimal HalfPi(int32_t digits, RoundingMode mode, bool negative) { return PiCore(digits, mode, 1, negative); }

int CompareMagnitudeToOne(const FullDecimal& x) { return FullDecimal::Compare(Abs(x), FullDecimal(1)); }

FullDecimal NearOneValue(int32_t digits, bool below)
{
    FullInt p = MultiplyByPow10(One(), digits + 5);
    return FullDecimal(below ? p - One() : p + One(), digits + 5);
}

FullDecimal NearOne(int32_t digits, RoundingMode mode, bool below) { return RoundToPrecision(NearOneValue(digits, below), digits, mode); }

// f(x) = x (1 + theta), 0 < |theta| <= x^2 with theta's sign known (C# TryTinyOdd)
bool TryTinyOdd(const FullDecimal& x, int32_t digits, RoundingMode mode, bool above, FullDecimal& result)
{
    int64_t ax = x.Precision() - 1 - x.Scale();
    int64_t grid = std::max<int64_t>(x.Scale(), digits - ax + 1);
    if (3 * ax + 3 > -grid - 2) return false;
    // near the scale limit the work moves t places up and the result t places back
    int64_t t = std::max<int64_t>(0, grid + 4 - FullDecimal::MaxScale);
    FullDecimal xs = t == 0 ? x : FullDecimal(x.Mantissa(), (int32_t)(x.Scale() - t));
    FullDecimal hair(One(), (int32_t)(grid + 4 - t));
    bool up = above != x.IsNegative();
    FullDecimal r = RoundToPrecision(up ? xs + hair : xs - hair, digits, mode);
    result = t == 0 ? r : FullDecimal(r.Mantissa(), FullDecimal::CheckScale(r.Scale() + t));
    return true;
}

int64_t TinyBits(const FullDecimal& x)
{
    int64_t ax = x.Precision() - 1 - x.Scale();
    return ax < 0 ? -ax * 10 / 3 + 4 : 0;
}

// the bit-burst paths of sin / cos and atan from this many bits (C# TrigBurstBits)
constexpr int64_t TrigBurstBits = 6000;

}  // namespace
namespace detail {
// for the tests: 0 by the threshold, 1 the series, 2 the bit-burst paths (per thread)
thread_local int t_trigPath = 0;
void SetTrigPath(int path) { t_trigPath = path; }
}  // namespace detail
namespace {
using detail::t_trigPath;

bool UseTrigBurst(int64_t bits) { return t_trigPath == 2 || (t_trigPath == 0 && bits >= TrigBurstBits); }
void AtanSeries(FullInt t, int W, FullInt& a, FullInt& e);
void AtanNewton(const FullInt& t, int W, FullInt& a, FullInt& e);

// atan(num / den) for num, den >= 0 with errors en, ed (C# AtanRatio)
bool AtanRatio(const FullInt& num, const FullInt& en, const FullInt& den, const FullInt& ed, int64_t w, FullInt& a, FullInt& e)
{
    int W = (int)w;
    bool swap = num > den;
    const FullInt& p = swap ? den : num;
    const FullInt& q = swap ? num : den;
    const FullInt& ep = swap ? ed : en;
    const FullInt& eq = swap ? en : ed;
    FullInt qq = q - eq;
    if (qq.Sign() <= 0) { a = FullInt(); e = One(); return false; }
    FullInt t = (p << W) / q;
    FullInt et = ((ep + ((t >> W) + One()) * eq) << W) / qq + One();
    if (UseTrigBurst(w)) AtanNewton(t, W, a, e);
    else AtanSeries(t, W, a, e);
    e = e + et;
    if (swap)
    {
        a = (PiFixed(w) >> 1) - a;
        e = e + FullInt(2);
    }
    return true;
}

// atan t for t = T * 2^-W in [0, 1], T exact: halvings and Taylor (C# AtanSeries)
void AtanSeries(FullInt t, int W, FullInt& a, FullInt& e)
{
    int64_t w = W;
    FullInt one = One() << W;
    int j = (t >> (W - 6)).IsZero() ? 0 : std::max(2, (int)(std::sqrt((double)w) * 0.3));   // 0.3 sqrt(w) measured best (stage 11)
    for (int i = 0; i < j; i++)
    {
        FullInt root = IntegerSqrt((one + ((t * t) >> W)) << W);
        t = (t << W) / (one + root);
    }
    FullInt t2 = (t * t) >> W;
    FullInt sum = t, term = t, part;
    int64_t n = 1;
    bool minus = true;
    for (uint64_t i = 3;; i += 2)
    {
        Multiply(term, term, t2);
        ShiftRight(term, term, W);
        if (term.IsZero()) break;
        DivRem(&part, term, i);
        if (minus) Subtract(sum, sum, part); else Add(sum, sum, part);
        minus = !minus;
        n++;
    }
    a = sum << j;
    e = FullInt(2 * n + 12) << j;
}

// atan t for t = T * 2^-W in [0, 1], T exact, by one Newton step on tan a = t (C# AtanNewton):
// atan t = a0 + atan z, z = (t cos a0 - sin a0) / (cos a0 + t sin a0)
void AtanNewton(const FullInt& t, int W, FullInt& a, FullInt& e)
{
    int W0 = W / 2 + 32;
    if (W0 >= W - 16)
    {
        AtanSeries(t, W, a, e);
        return;
    }
    int sh = W - W0;
    FullInt a0, e0;
    if (t_trigPath == 0 && W0 >= TrigBurstBits) AtanNewton(t >> sh, W0, a0, e0);
    else AtanSeries(t >> sh, W0, a0, e0);
    FullInt e0w = (e0 + One()) << sh;
    FullInt a0w = a0 << sh;
    FullInt c, sn;
    int64_t cerr;
    BurstSinCos(a0w, W, W, c, sn, cerr);
    FullInt num = ((t * c) >> W) - sn;
    FullInt den = c + ((t * sn) >> W);
    FullInt z = (num << W) / den;
    a = a0w + z;
    e = FullInt(3 * cerr + 3) + ((e0w * e0w) >> (W - 1)) + FullInt(2);
}

void SinCosSeries(const FullInt& r, int64_t b1, int64_t bits, int64_t tiny, FullInt& c, FullInt& s, FullInt& eSc, int64_t& w);

// sin, cos, tan (C# SinCosTan)
bool SinCosTan(Fn f, const FullDecimal& x, int64_t bits, FullInt& a, FullInt& e, int64_t& w)
{
    int64_t axe = x.Precision() - 1 - x.Scale();
    int64_t pk = 64 + (axe > 0 ? axe * 10 / 3 + 8 : 0);
    FullInt hp64 = PiFixed(pk) >> 1;
    FullInt ax64 = ToFixed(Abs(x), pk);
    FullInt kq = (ax64 + (hp64 >> 1)) / hp64;
    if (x.IsNegative()) kq = -kq;
    int kb = (int)kq.GetBitLength();
    int64_t b1 = bits + kb + 16;
    FullInt r;
    while (true)
    {
        FullInt hp = PiFixed(b1) >> 1;
        r = ToFixed(x, b1) - kq * hp;
        int64_t rb = r.GetBitLength();
        if (rb >= bits + 16) break;
        b1 += r.IsZero() ? b1 : bits + 24 - rb;
    }
    FullInt er = Abs(kq) * FullInt(2) + FullInt(2);
    int64_t tiny = std::max<int64_t>(0, b1 - r.GetBitLength());
    FullInt s, c, eSc;
    if (UseTrigBurst(bits))
    {
        w = bits + 48 + tiny;
        int64_t cerr;
        BurstSinCos(r, b1, w, c, s, cerr);
        eSc = FullInt(cerr) + RescaleUp(er, b1, w) + One();
    }
    else
    {
        SinCosSeries(r, b1, bits, tiny, c, s, eSc, w);
        eSc = eSc + RescaleUp(er, b1, w) + One();
    }
    int q = static_cast<int>(kq & FullInt(3));
    FullInt sinX = q == 0 ? s : q == 1 ? c : q == 2 ? -s : -c;
    FullInt cosX = q == 0 ? c : q == 1 ? -s : q == 2 ? -c : s;
    if (f == Fn::Sin) { a = sinX; e = eSc; return true; }
    if (f == Fn::Cos) { a = cosX; e = eSc; return true; }
    FullInt den = Abs(cosX) - eSc;
    if (den.Sign() <= 0) { a = FullInt(); e = One(); return false; }
    int Wt = (int)w;
    a = (sinX << Wt) / cosX;
    e = ((eSc + ((Abs(a) >> Wt) + One()) * eSc) << Wt) / den + FullInt(2);
    return true;
}

// cos r, sin r by halvings, Taylor and doublings (C# SinCosSeries)
void SinCosSeries(const FullInt& r, int64_t b1, int64_t bits, int64_t tiny, FullInt& c, FullInt& s, FullInt& eSc, int64_t& w)
{
    int j = std::max(4, (int)(std::sqrt((double)bits) * 0.5));
    w = bits + 2LL * j + 40 + tiny;
    int W = (int)w;
    FullInt one = One() << W;
    FullInt y = Rescale(r, b1 + j, w);
    bool neg = y.IsNegative();
    FullInt ay = Abs(y);
    FullInt y2 = (ay * ay) >> W;
    s = ay;
    c = one;
    FullInt ts = ay, tc = one;
    int64_t n = 0;
    for (uint64_t i = 1;; i++)
    {
        Multiply(tc, tc, y2); ShiftRight(tc, tc, W); DivRem(&tc, tc, (2 * i - 1) * (2 * i));
        Multiply(ts, ts, y2); ShiftRight(ts, ts, W); DivRem(&ts, ts, (2 * i) * (2 * i + 1));
        if (tc.IsZero() && ts.IsZero()) break;
        if ((i & 1) == 1) { Subtract(c, c, tc); Subtract(s, s, ts); }
        else { Add(c, c, tc); Add(s, s, ts); }
        n++;
    }
    if (neg) s = -s;
    for (int i = 0; i < j; i++)
    {
        FullInt s2 = (s * c) >> (W - 1);
        c = (c * c - s * s) >> W;
        s = s2;
    }
    eSc = (One() << (2 * j)) * FullInt(4 * n + 16);
}

bool AsinAcos(Fn f, const FullDecimal& x, int64_t bits, FullInt& a, FullInt& e, int64_t& w)
{
    FullDecimal ax = Abs(x);
    FullDecimal d = (FullDecimal(1) - ax) * (FullDecimal(1) + ax);
    int64_t extra;
    if (f == Fn::Asin) extra = TinyBits(x);
    else
    {
        FullDecimal om = FullDecimal(1) - x;
        int64_t e1 = om.Precision() - 1 - om.Scale();
        extra = e1 < 0 ? -e1 * 10 / 6 + 4 : 0;
    }
    w = bits + extra + 16;
    FullInt s = IntegerSqrt(ToFixed(d, 2 * w));
    FullInt xf = ToFixed(ax, w);
    bool ok = f == Fn::Asin ? AtanRatio(xf, One(), s, FullInt(2), w, a, e) : AtanRatio(s, FullInt(2), xf, One(), w, a, e);
    if (!ok) return false;
    if (f == Fn::Asin) { if (x.IsNegative()) a = -a; }
    else if (x.IsNegative()) { a = PiFixed(w) - a; e = e + FullInt(2); }
    return true;
}

bool Hyperbolic(Fn f, const FullDecimal& x, int64_t bits, FullInt& a, FullInt& e, int64_t& w, int64_t& k)
{
    k = 0;
    FullDecimal ax = Abs(x);
    bool small = FullDecimal::Compare(ax, Half()) < 0;
    if (small && f != Fn::Cosh)
    {
        w = bits + TinyBits(x) + 24;
        int W = (int)w;
        FullInt xf = ToFixed(ax, w);
        FullInt x2 = (xf * xf) >> W;
        FullInt s = xf, term = xf;
        int64_t n = 0;
        for (uint64_t i = 1;; i++)
        {
            Multiply(term, term, x2);
            ShiftRight(term, term, W);
            DivRem(&term, term, (2 * i) * (2 * i + 1));
            if (term.IsZero()) break;
            Add(s, s, term);
            n++;
        }
        FullInt es = FullInt(2 * n + 6);
        if (f == Fn::Sinh) { a = x.IsNegative() ? -s : s; e = es; return true; }
        FullInt one = One() << W;
        FullInt c = IntegerSqrt((one + ((s * s) >> W)) << W);
        FullInt ec = es + FullInt(2);
        FullInt t = (s << W) / c;
        e = ((es + ((t >> W) + One()) * ec) << W) / (c - ec) + One();
        a = x.IsNegative() ? -t : t;
        return true;
    }
    if (f == Fn::Tanh)
    {
        int64_t bz = bits + 40, ku;
        FullInt p, ep;
        ExpFixed(ToFixed(ax * FullDecimal(2), bz), One(), bz, bits + 8, p, ep, w, ku);
        FullInt pk = Pow(FullInt(10), (int)ku);
        FullInt u = p * pk, eu = ep * pk;
        int W = (int)w;
        FullInt one = One() << W;
        FullInt up1 = u + one;
        FullInt t = ((u - one) << W) / up1;
        a = x.IsNegative() ? -t : t;
        e = ((eu << (2 * W + 1)) / (up1 * up1)) + FullInt(2);
        return true;
    }
    int64_t b = bits + 8, bz2 = b + 40, k1, k2, w2;
    FullInt z = ToFixed(ax, bz2), p1, e1, p2, e2;
    ExpFixed(z, One(), bz2, b, p1, e1, w, k1);
    if (FullDecimal::Compare(ax, FullDecimal(FullInt((b + 24) * 347), 3)) > 0)
    {
        a = p1;
        e = e1 + (p1 >> (int)(b + 16)) + One();
        w += 1;
        if (f == Fn::Sinh && x.IsNegative()) a = -a;
        k = k1;
        return true;
    }
    ExpFixed(-z, One(), bz2, b, p2, e2, w2, k2);
    FullInt pk1 = Pow(FullInt(10), (int)(k1 - k2));
    a = f == Fn::Sinh ? p1 * pk1 - p2 : p1 * pk1 + p2;
    e = e1 * pk1 + e2;
    w += 1;
    k = k2;
    if (f == Fn::Sinh && x.IsNegative()) a = -a;
    return true;
}

bool InverseHyperbolic(Fn f, const FullDecimal& x, int64_t bits, FullInt& a, FullInt& e, int64_t& w)
{
    FullDecimal ax = Abs(x);
    int64_t extra;
    if (f == Fn::Acosh)
    {
        // x below 10 only: x - 1 of a huge x would be built exactly (audit M8); from 10 on the extra bits are 0
        extra = 0;
        if (x.Precision() - 1 - x.Scale() < 1)
        {
            FullDecimal om = x - FullDecimal(1);
            int64_t e1 = om.Precision() - 1 - om.Scale();
            extra = e1 < 0 ? -e1 * 10 / 6 + 4 : 0;
        }
    }
    else extra = TinyBits(x);
    int64_t axe = x.Precision() - 1 - x.Scale();
    if (f != Fn::Atanh && axe > 0 && 2 * axe * 10 / 3 > bits + 40)
    {
        LnFixed(ax * FullDecimal(2), bits + 16, a, e, w);
        e = e + ((One() << (int)w) >> (int)std::min<int64_t>(INT32_MAX, 6 * axe)) + One();
        if (f == Fn::Asinh && x.IsNegative()) a = -a;
        return true;
    }
    w = bits + extra + 24;
    int W = (int)w;
    FullInt y, ey;
    if (f == Fn::Atanh)
    {
        FullDecimal np = FullDecimal(1) + ax, dm = FullDecimal(1) - ax;
        int64_t sd = (int64_t)dm.Scale() - np.Scale();
        FullInt mn = np.Mantissa(), md = dm.Mantissa();
        if (sd >= 0) mn = MultiplyByPow10(mn, (int)sd); else md = MultiplyByPow10(md, (int)-sd);
        y = (mn << W) / md;
        ey = One();
    }
    else
    {
        FullDecimal under = f == Fn::Asinh ? x * x + FullDecimal(1) : (x - FullDecimal(1)) * (x + FullDecimal(1));
        y = ToFixed(ax, w) + IntegerSqrt(ToFixed(under, 2 * w));
        ey = FullInt(3);
    }
    LnOfFixed(y, ey, w, a, e);
    if (f == Fn::Atanh) w += 1;
    if (x.IsNegative() && f != Fn::Acosh) a = -a;
    return true;
}

bool TrigFixed(Fn f, const FullDecimal& x, int64_t bits, FullInt& a, FullInt& e, int64_t& w, int64_t& k)
{
    k = 0;
    switch (f)
    {
    case Fn::Sin: case Fn::Cos: case Fn::Tan: return SinCosTan(f, x, bits, a, e, w);
    case Fn::Atan:
    {
        w = bits + TinyBits(x) + 16;
        bool ok = AtanRatio(ToFixed(Abs(x), w), One(), One() << (int)w, FullInt(), w, a, e);
        if (x.IsNegative()) a = -a;
        return ok;
    }
    case Fn::Asin: case Fn::Acos: return AsinAcos(f, x, bits, a, e, w);
    case Fn::Sinh: case Fn::Cosh: case Fn::Tanh: return Hyperbolic(f, x, bits, a, e, w, k);
    default: return InverseHyperbolic(f, x, bits, a, e, w);
    }
}

FullDecimal Atan2Core(const FullDecimal& y, const FullDecimal& x, int32_t digits, RoundingMode mode);

FullDecimal TrigCore(Fn f, const FullDecimal& x, int32_t digits, RoundingMode mode)
{
    switch (f)
    {
    case Fn::Asin: case Fn::Acos:
        if (CompareMagnitudeToOne(x) > 0) throw std::out_of_range("FullDecimal: the argument must be in [-1, 1].");
        break;
    case Fn::Acosh:
        if (FullDecimal::Compare(x, FullDecimal(1)) < 0) throw std::out_of_range("FullDecimal: the argument must be at least 1.");
        break;
    case Fn::Atanh:
        if (CompareMagnitudeToOne(x) >= 0) throw std::out_of_range("FullDecimal: the argument must be in (-1, 1).");
        break;
    default: break;
    }
    if (x.IsZero())
    {
        if (f == Fn::Cos || f == Fn::Cosh) return FullDecimal(1);
        if (f == Fn::Acos) return HalfPi(digits, mode, false);
        return FullDecimal();
    }
    if ((f == Fn::Acos || f == Fn::Acosh) && x == FullDecimal(1)) return FullDecimal();
    if (f == Fn::Acos && x == FullDecimal(-1)) return PiCore(digits, mode, 0);
    if (f == Fn::Asin && CompareMagnitudeToOne(x) == 0) return HalfPi(digits, mode, x.IsNegative());
    FullDecimal tiny;
    switch (f)
    {
    case Fn::Sin: case Fn::Atan: case Fn::Tanh: case Fn::Asinh:
        if (TryTinyOdd(x, digits, mode, false, tiny)) return tiny;
        break;
    case Fn::Tan: case Fn::Asin: case Fn::Sinh: case Fn::Atanh:
        if (TryTinyOdd(x, digits, mode, true, tiny)) return tiny;
        break;
    case Fn::Cos: case Fn::Cosh:
    {
        int64_t ax = x.Precision() - 1 - x.Scale();
        if (2 * ax + 2 < -(digits + 3LL)) return RoundToPrecision(NearOneValue(digits, f == Fn::Cos), digits, mode);
        break;
    }
    default: break;
    }
    if ((f == Fn::Sinh || f == Fn::Cosh) && x.Precision() - 1 - x.Scale() >= 10)
        throw std::overflow_error("FullDecimal: the result leaves the scale range.");
    if (f == Fn::Tanh && FullDecimal::Compare(Abs(x), FullDecimal(FullInt((digits + 5LL) * 1152 + 2000), 3)) > 0)
    {
        FullDecimal near = NearOneValue(digits, true);
        return x.IsNegative() ? -RoundToPrecision(near, digits, NegateMode(mode, true)) : RoundToPrecision(near, digits, mode);
    }
    if (f == Fn::Atan) return Atan2Core(x, FullDecimal(1), digits, mode);   // atan x = atan2(x, 1)
    int64_t bits = StartBits(digits);
    while (true)
    {
        FullInt a, e;
        int64_t w, k;
        FullDecimal r;
        if (TrigFixed(f, x, bits, a, e, w, k) && TryRoundInterval(a, e, w, digits, mode, k, r)) return r;
        bits = NextBits(bits, digits);
    }
}

// my * 10^ds / mx as an exact decimal when it is one (C# TryExactRatio)
bool TryExactRatio(const FullInt& my, const FullInt& mx, int64_t ds, bool negative, FullDecimal& result)
{
    FullInt g = GreatestCommonDivisor(my, mx);
    FullInt num = my / g, den = mx / g;
    int64_t i2 = TrailingZeroBits(den);
    den = den >> (int)i2;
    int64_t i5 = 0;
    while (!den.IsOne() && DivRem(nullptr, den, 5u) == 0) { DivRem(&den, den, 5u); i5++; }
    if (!den.IsOne()) return false;
    int64_t k = std::max(i2, i5);
    if (k > 100000) return false;
    if (k > i2) num = num << (int)(k - i2);
    if (k > i5) num = num * Pow(FullInt(5), (int)(k - i5));
    int64_t scale = k - ds;
    if (scale > FullDecimal::MaxScale || scale < -FullDecimal::MaxScale) return false;
    result = FullDecimal(negative ? -num : num, (int32_t)scale);
    return true;
}

// atan2 (C# Atan2Core): a tiny ratio with the power of ten kept apart, a huge one or a tiny one with
// x < 0 as pi/2 or pi within a quarter unit, else the plain ratio (whose powers of ten are then small)
FullDecimal Atan2Core(const FullDecimal& y, const FullDecimal& x, int32_t digits, RoundingMode mode)
{
    if (y.IsZero()) return x.IsNegative() ? PiCore(digits, mode, 0) : FullDecimal();
    if (x.IsZero()) return HalfPi(digits, mode, y.IsNegative());
    int64_t ay = y.Precision() - 1 - y.Scale(), ax = x.Precision() - 1 - x.Scale(), ar = ay - ax;
    int64_t ds = (int64_t)x.Scale() - y.Scale();
    FullInt my = Abs(y.Mantissa()), mx = Abs(x.Mantissa());
    const double Log2Of10 = 3.3219280948873623;
    int64_t bits = StartBits(digits);
    if (!x.IsNegative() && ar < 0)
    {
        FullDecimal exact, tiny;
        if (TryExactRatio(my, mx, ds, y.IsNegative(), exact) && TryTinyOdd(exact, digits, mode, false, tiny)) return tiny;
        while (-(ar + 1) * 2 * Log2Of10 >= (double)(bits + 10))
        {
            int64_t w = bits + 8 + mx.GetBitLength() - my.GetBitLength();
            CheckBits(w < 0 ? -w : w);
            FullInt q = w >= 0 ? (my << (int)w) / mx : (my >> (int)-w) / mx;
            FullDecimal r;
            if (TryRoundInterval(y.IsNegative() ? -q : q, FullInt(2), w, digits, mode, ds, r)) return r;
            bits = NextBits(bits, digits);
        }
    }
    while (true)
    {
        int64_t w = bits + 16;
        FullInt a, e;
        bool ok;
        if ((ar - 1) * Log2Of10 >= (double)(w + 2))
        {
            a = PiFixed(w) >> 1;
            e = FullInt(2);
            ok = true;
        }
        else if (x.IsNegative() && -(ar + 1) * Log2Of10 >= (double)(w + 2))
        {
            a = PiFixed(w);
            e = FullInt(3);
            ok = true;
        }
        else
        {
            int64_t extra = !x.IsNegative() && ar < 0 ? -ar * 10 / 3 + 4 : 0;
            w += extra;
            CheckBits(w + (ds < 0 ? -ds : ds) * 10 / 3);
            FullInt ny = my, nx = mx;
            if (ds >= 0) ny = MultiplyByPow10(ny, (int)ds); else nx = MultiplyByPow10(nx, (int)-ds);
            ok = AtanRatio(ny, FullInt(), nx, FullInt(), w, a, e);
            if (ok && x.IsNegative()) { a = PiFixed(w) - a; e = e + FullInt(2); }
        }
        if (ok)
        {
            if (y.IsNegative()) a = -a;
            FullDecimal r;
            if (TryRoundInterval(a, e, w, digits, mode, 0, r)) return r;
        }
        bits = NextBits(bits, digits);
    }
}

FullDecimal CheckedTrig(Fn f, const FullDecimal& x, int32_t digits, RoundingMode mode)
{
    CheckFunctionArguments(digits, mode);
    return TrigCore(f, x, digits, mode);
}

}  // namespace

FullDecimal Pi(int32_t digits, RoundingMode mode)
{
    CheckFunctionArguments(digits, mode);
    return PiCore(digits, mode, 0);
}
FullDecimal E(int32_t digits, RoundingMode mode)
{
    CheckFunctionArguments(digits, mode);
    return ExpCore(FullDecimal(1), digits, mode);
}
#define FULLDECIMAL_TRIG(Name)                                                                             \
    FullDecimal Name(const FullDecimal& value) { return TrigCore(Fn::Name, value, FullDecimal::DefaultDigits, RoundingMode::HalfEven); } \
    FullDecimal Name(const FullDecimal& value, int32_t digits, RoundingMode mode) { return CheckedTrig(Fn::Name, value, digits, mode); }
FULLDECIMAL_TRIG(Sin)
FULLDECIMAL_TRIG(Cos)
FULLDECIMAL_TRIG(Tan)
FULLDECIMAL_TRIG(Asin)
FULLDECIMAL_TRIG(Acos)
FULLDECIMAL_TRIG(Atan)
FULLDECIMAL_TRIG(Sinh)
FULLDECIMAL_TRIG(Cosh)
FULLDECIMAL_TRIG(Tanh)
FULLDECIMAL_TRIG(Asinh)
FULLDECIMAL_TRIG(Acosh)
FULLDECIMAL_TRIG(Atanh)
#undef FULLDECIMAL_TRIG
FullDecimal Atan2(const FullDecimal& y, const FullDecimal& x) { return Atan2Core(y, x, FullDecimal::DefaultDigits, RoundingMode::HalfEven); }
FullDecimal Atan2(const FullDecimal& y, const FullDecimal& x, int32_t digits, RoundingMode mode)
{
    CheckFunctionArguments(digits, mode);
    return Atan2Core(y, x, digits, mode);
}


// for the tests only (declared there): the two computations of pi * 2^bits
namespace detail {
FullInt PiFixedChudnovsky(int64_t bits) { return ChudnovskyPiFixed(bits); }
FullInt PiFixedMachin(int64_t bits) { return MachinPiFixed(bits); }
FullDecimal ExpByPath(const FullDecimal& x, int32_t digits, RoundingMode mode, int burst) { return ExpCore(x, digits, mode, burst); }
FullDecimal LogByPath(const FullDecimal& x, int32_t digits, RoundingMode mode, int newton) { return LogCore(x, digits, mode, newton); }
}  // namespace detail
}  // namespace fullnumerics
