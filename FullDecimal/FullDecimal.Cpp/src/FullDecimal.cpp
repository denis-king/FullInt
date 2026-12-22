// Port of FullDecimal/FullDecimal.Core (C# is master): + − ×, compare, the hash, the text form.
#include <fullnumerics/FullDecimal.h>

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

// ---------------------------------------------------------------- + − ×

void Add(FullDecimal& result, const FullDecimal& a, const FullDecimal& b)
{
    int32_t sa = a.Scale(), sb = b.Scale(), s = sa > sb ? sa : sb;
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
    FullInt m;
    if (sa < sb && !a.IsZero()) m = MultiplyByPow10(a.Mantissa(), sb - sa) - b.Mantissa();
    else if (sb < sa && !b.IsZero()) m = a.Mantissa() - MultiplyByPow10(b.Mantissa(), sa - sb);
    else m = a.Mantissa() - b.Mantissa();
    result = FullDecimal(std::move(m), s);
}

void Multiply(FullDecimal& result, const FullDecimal& a, const FullDecimal& b)
{
    int32_t s = FullDecimal::CheckScale((int64_t)a.Scale() + b.Scale());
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

std::ostream& operator<<(std::ostream& os, const FullDecimal& value) { return os << value.ToString(); }

}  // namespace fullnumerics
