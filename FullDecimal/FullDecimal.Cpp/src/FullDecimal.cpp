// Port of FullDecimal/FullDecimal.Core (C# is master): + − ×, compare, the hash, the text form,
// rounding, the integer division, the conversions with double / float and the integers.
#include <fullnumerics/FullDecimal.h>

#include <bit>
#include <charconv>
#include <cmath>
#include <cstring>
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

void FullDecimal::CheckDigits(int64_t estimate)
{
    if (estimate > ResourceDigits)
        throw std::overflow_error("FullDecimal: the result would have about " + std::to_string(estimate) + " digits, above the limit of " + std::to_string(ResourceDigits) + ".");
}

// ---------------------------------------------------------------- + − ×

namespace {

void CheckAddDigits(const FullDecimal& a, const FullDecimal& b, int32_t s)
{
    int64_t da = a.IsZero() ? 0 : a.Precision() + (s - a.Scale()), db = b.IsZero() ? 0 : b.Precision() + (s - b.Scale());
    FullDecimal::CheckDigits((da > db ? da : db) + 1);
}

}  // namespace

void Add(FullDecimal& result, const FullDecimal& a, const FullDecimal& b)
{
    int32_t sa = a.Scale(), sb = b.Scale(), s = sa > sb ? sa : sb;
    if (sa != sb) CheckAddDigits(a, b, s);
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
    if (sa != sb) CheckAddDigits(a, b, s);
    FullInt m;
    if (sa < sb && !a.IsZero()) m = MultiplyByPow10(a.Mantissa(), sb - sa) - b.Mantissa();
    else if (sb < sa && !b.IsZero()) m = a.Mantissa() - MultiplyByPow10(b.Mantissa(), sa - sb);
    else m = a.Mantissa() - b.Mantissa();
    result = FullDecimal(std::move(m), s);
}

void Multiply(FullDecimal& result, const FullDecimal& a, const FullDecimal& b)
{
    int32_t s = FullDecimal::CheckScale((int64_t)a.Scale() + b.Scale());
    FullDecimal::CheckDigits(a.Precision() + b.Precision());
    result = FullDecimal(a.Mantissa() * b.Mantissa(), s);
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

const uint64_t Inv10 = PowMod(10, HashP - 2);

uint64_t Pow10Word(int k) noexcept
{
    uint64_t p = 1;
    while (k-- > 0) p *= 10;
    return p;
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
    while (scale > -MaxScale && DivRem(nullptr, m, 10u) == 0)
    {
        // by up to 19 digits at a time once the first zero is seen
        int step = 19;
        while (step > 1 && (scale - step < -MaxScale || DivRem(nullptr, m, Pow10Word(step)) != 0)) step--;
        FullInt rem;
        DivRemByPow10(m, rem, m, step);
        scale -= step;
    }
    return FullDecimal(std::move(m), (int32_t)scale);
}

// ---------------------------------------------------------------- text

std::string FullDecimal::ToString() const
{
    std::string digits = Abs(mantissa_).ToString();
    std::string out;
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
            out.append(digits, 0, digits.size() - (size_t)scale);
            out += '.';
            out.append(digits, digits.size() - (size_t)scale, std::string::npos);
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
            out.append(digits, 1, std::string::npos);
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
    FullDecimal::CheckDigits(w);
    int64_t scale = w - 1 - eq;
    int64_t k = scale - ideal;
    FullDecimal::CheckDigits(std::max(pa + std::max<int64_t>(k, 0), pb + std::max<int64_t>(-k, 0)));
    FullInt n = k > 0 ? MultiplyByPow10(ma, (int)k) : ma;
    FullInt d = k < 0 ? MultiplyByPow10(mb, (int)-k) : mb;
    FullInt r;
    FullInt q = DivRem(n, d, r);
    if (!r.IsZero())
    {
        auto c = (r << 1) <=> d;
        int half = c < 0 ? -1 : c > 0 ? 1 : 0;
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
        while (scale > ideal && DivRem(nullptr, q, 10u) == 0)
        {
            int step = (int)std::min<int64_t>(19, scale - ideal);
            while (step > 1 && DivRem(nullptr, q, Pow10Word(step)) != 0) step--;
            FullInt rem;
            q = DivRemByPow10(q, step, rem);
            scale -= step;
        }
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

FullDecimal FullDecimal::FromDouble(double value)
{
    if (!std::isfinite(value)) throw std::overflow_error("FullDecimal: NaN and the infinities have no decimal value.");
    char buf[64];
    auto res = std::to_chars(buf, buf + sizeof buf, value);   // the shortest round trip
    return Parse(std::string_view(buf, (size_t)(res.ptr - buf)));
}

FullDecimal FullDecimal::FromFloat(float value)
{
    if (!std::isfinite(value)) throw std::overflow_error("FullDecimal: NaN and the infinities have no decimal value.");
    char buf[64];
    auto res = std::to_chars(buf, buf + sizeof buf, value);
    return Parse(std::string_view(buf, (size_t)(res.ptr - buf)));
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

// the trailing zeros of q removed while scale > minScale
void StripZeros(FullInt& q, int64_t& scale, int64_t minScale)
{
    while (scale > minScale && DivRem(nullptr, q, 10u) == 0)
    {
        int step = (int)std::min<int64_t>(19, scale - minScale);
        while (step > 1 && DivRem(nullptr, q, Pow10Word(step)) != 0) step--;
        FullInt rem;
        q = DivRemByPow10(q, step, rem);
        scale -= step;
    }
}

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
    FullDecimal::CheckDigits(w + 1);
    int64_t t = w - ar;
    int64_t e = n * t - s;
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

}  // namespace fullnumerics
