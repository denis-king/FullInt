// FullDecimal: arbitrary-precision decimal numbers on FullInt (docs/FULLDECIMAL_DESIGN.md).
//
// The C# version (FullDecimal/FullDecimal.Core) is master; this is its semantic mirror (design
// §2.4): the same values, results, rules and text, not the same layout. value = mantissa ×
// 10^(−scale), the sign in the mantissa. No compact / big split: C++ FullInt keeps small values
// inline already.
//
// Rules (stages 4, 6): + − × exact (scale: the larger / the sum); trailing zeros kept (1.50 has scale
// 2) and equal by value to the shorter form; zero has no sign; the scale is checked against
// ±MaxScale (std::overflow_error, C# OverflowException); compare by sign, then the adjusted
// exponent, only then aligned (D5); the hash (m mod p)·(10⁻¹)^scale mod p, p = 2^61 − 1 (§3.5).
#pragma once

#include <fullnumerics/FullDecimalVersion.h>
#include <fullnumerics/FullInt.h>
#include <fullnumerics/RoundingMode.h>
#include <fullnumerics/Version.h>

#include <compare>
#include <concepts>
#include <cstdint>
#include <iosfwd>
#include <span>
#include <string>
#include <string_view>
#include <vector>

#if FULLINT_VERSION < FULLINT_MAKE_VERSION(1, 0, 0)
#error "FullDecimal needs FullInt 1.0 or later (RoundingMode, MultiplyByPow10, GetDecimalDigitCount)"
#endif

namespace fullnumerics {

class FullDecimal
{
public:
    // the largest scale and the negated smallest: 2^30 − 64
    static constexpr int32_t MaxScale = (1 << 30) - 64;

    FullDecimal() noexcept = default;   // 0, scale 0

    // integers: scale 0 (C# implicit conversions)
    template <std::integral T>
        requires(!std::same_as<T, bool>)
    FullDecimal(T value) noexcept : mantissa_(value) {}

    FullDecimal(const FullInt& value) : mantissa_(value) {}   // scale 0
    FullDecimal(FullInt&& value) noexcept : mantissa_(std::move(value)) {}

    // mantissa × 10^(−scale); std::overflow_error when |scale| > MaxScale
    FullDecimal(FullInt mantissa, int32_t scale) : mantissa_(std::move(mantissa)), scale_(CheckScale(scale)) {}

    // The invariant text form (C# ToString): plain for scale ≥ 0 down to 28 zeros after the point
    // ("1.50", "0.0001"), scientific otherwise ("1E+3", "1.20E+4", "1E-29"); Parse gives back the
    // same value and scale.
    std::string ToString() const;

    // Optional white space, an optional sign, digits with an optional point (at least one digit),
    // an optional exponent (e or E, an optional sign, digits); the scale is the digits after the
    // point minus the exponent ("1.50": 2, "1E+3": −3, "150e-2" is 1.50). std::invalid_argument
    // for other text, std::overflow_error for a scale outside ±MaxScale.
    static FullDecimal Parse(std::string_view text);
    // false (result 0) for invalid text or a scale out of range
    static bool TryParse(std::string_view text, FullDecimal& result);

    const FullInt& Mantissa() const noexcept { return mantissa_; }
    int32_t Scale() const noexcept { return scale_; }
    int Sign() const noexcept { return mantissa_.Sign(); }
    bool IsZero() const noexcept { return mantissa_.IsZero(); }
    bool IsNegative() const noexcept { return mantissa_.IsNegative(); }
    // the decimal digits of the mantissa, trailing zeros included (1 for zero)
    int64_t Precision() const { return mantissa_.GetDecimalDigitCount(); }
    // the trailing zeros of the mantissa removed (the scale lowered, also below zero: 100 becomes
    // 1E+2); zero becomes 0 with scale 0
    FullDecimal StripTrailingZeros() const;

    // −1, 0 or 1 by value (1.5 == 1.50)
    static int Compare(const FullDecimal& left, const FullDecimal& right);

    // the nearest double / float (ties to even, rounded once); beyond the range ±infinity, below ±0
    explicit operator double() const;
    explicit operator float() const;
    // the shortest decimal that converts back to the same double / float (0.1 gives 0.1);
    // std::overflow_error for NaN and the infinities (C#: the explicit conversions)
    static FullDecimal FromDouble(double value);
    static FullDecimal FromFloat(float value);
    // the exact value of the double (0.1 gives 0.1000000000000000055511151231257827…)
    static FullDecimal FromDoubleExact(double value);

    // The binary form (C#: ToByteArray, TryWriteBytes, the constructor from bytes; a stable format):
    // the scale as a zigzag LEB128 varint, then the mantissa as FullInt::ToBytes gives it (two's
    // complement, least significant first, the fewest bytes): 1.50 is 04 96 00. FromBytes throws
    // std::invalid_argument for an input that is not one, std::overflow_error for a scale out of range.
    static FullDecimal FromBytes(std::span<const uint8_t> bytes);
    size_t GetByteCount() const;
    std::vector<uint8_t> ToBytes() const;
    // false (nothing written) when destination is too short
    bool TryWriteBytes(std::span<uint8_t> destination, size_t& bytesWritten) const;

    // the integer part, truncated toward zero (C#: explicit conversions); the integer types throw
    // std::overflow_error when out of range
    explicit operator FullInt() const { return TruncatedInteger(); }
    template <std::integral T>
        requires(!std::same_as<T, bool>)
    explicit operator T() const
    {
        // 40 or more integer digits are out of range for any of these types: decided before 10^k is built
        if (!IsZero() && Precision() - 1 - (int64_t)scale_ >= 39) throw std::overflow_error("FullDecimal: out of the target type's range");
        return static_cast<T>(TruncatedInteger());
    }
    FullInt TruncatedInteger() const;
    size_t Hash() const noexcept;

    static int32_t CheckScale(int64_t scale);
    // the resource rule (design §3.4): a result estimated above this many digits throws
    // std::overflow_error before any memory is taken; provisional, chosen at stage 9 (C# the same)
    static constexpr int64_t ResourceDigits = 1000000000;
    static void CheckDigits(int64_t estimate);
    // the default precision of the division: 19 significant digits
    static constexpr int32_t DefaultDigits = 19;

private:
    // the in-place forms write into result's mantissa buffer (FullInt's Add / Multiply into)
    friend void Add(FullDecimal& result, const FullDecimal& a, const FullDecimal& b);
    friend void Subtract(FullDecimal& result, const FullDecimal& a, const FullDecimal& b);
    friend void Multiply(FullDecimal& result, const FullDecimal& a, const FullDecimal& b);

    FullInt mantissa_;
    int32_t scale_ = 0;
};

// exact; + −: the larger scale, ×: the sum of the scales
FullDecimal operator+(const FullDecimal& a, const FullDecimal& b);
FullDecimal operator-(const FullDecimal& a, const FullDecimal& b);
FullDecimal operator*(const FullDecimal& a, const FullDecimal& b);
FullDecimal operator-(const FullDecimal& a);
inline FullDecimal operator+(const FullDecimal& a) { return a; }

// The rounded division (C# FullDecimal.Divide.cs). The default path (operator /, Divide(a, b)):
// max(19, the integer digits of the quotient) significant digits, half to even, never rounded
// left of the point; the explicit path: exactly `digits` digits by the mode. An exact quotient that
// fits keeps the scale closest to scale(a) − scale(b). std::domain_error for a zero divisor,
// std::out_of_range for digits < 1.
FullDecimal Divide(const FullDecimal& a, const FullDecimal& b);
FullDecimal Divide(const FullDecimal& a, const FullDecimal& b, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
inline FullDecimal operator/(const FullDecimal& a, const FullDecimal& b) { return Divide(a, b); }
inline FullDecimal& operator/=(FullDecimal& a, const FullDecimal& b) { return a = Divide(a, b); }

// rounded arithmetic: the exact result rounded to at most `digits` significant digits; an addend far
// below the other's last kept digit costs nothing
FullDecimal Add(const FullDecimal& a, const FullDecimal& b, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Subtract(const FullDecimal& a, const FullDecimal& b, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Multiply(const FullDecimal& a, const FullDecimal& b, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);

// in place for hot loops (result may be an operand)
void Add(FullDecimal& result, const FullDecimal& a, const FullDecimal& b);
void Subtract(FullDecimal& result, const FullDecimal& a, const FullDecimal& b);
void Multiply(FullDecimal& result, const FullDecimal& a, const FullDecimal& b);

inline FullDecimal& operator+=(FullDecimal& a, const FullDecimal& b) { Add(a, a, b); return a; }
inline FullDecimal& operator-=(FullDecimal& a, const FullDecimal& b) { Subtract(a, a, b); return a; }
inline FullDecimal& operator*=(FullDecimal& a, const FullDecimal& b) { Multiply(a, a, b); return a; }
// +1 / -1, the scale kept (C# ++ / --)
inline FullDecimal& operator++(FullDecimal& a) { Add(a, a, FullDecimal(1)); return a; }
inline FullDecimal& operator--(FullDecimal& a) { Subtract(a, a, FullDecimal(1)); return a; }
inline FullDecimal operator++(FullDecimal& a, int) { FullDecimal old = a; ++a; return old; }
inline FullDecimal operator--(FullDecimal& a, int) { FullDecimal old = a; --a; return old; }

// Rounding (C# FullDecimal.Rounding.cs). Round: to `decimals` digits after the point, the scale of
// the result is `decimals` (fewer digits rounded, more zeros appended; negative decimals round left
// of the point); std::overflow_error when |decimals| > MaxScale. Truncate / Floor / Ceiling: scale 0.
FullDecimal Round(const FullDecimal& value, int32_t decimals = 0, RoundingMode mode = RoundingMode::HalfEven);
inline FullDecimal Round(const FullDecimal& value, RoundingMode mode) { return Round(value, 0, mode); }
inline FullDecimal Truncate(const FullDecimal& value) { return Round(value, 0, RoundingMode::Down); }
inline FullDecimal Floor(const FullDecimal& value) { return Round(value, 0, RoundingMode::Floor); }
inline FullDecimal Ceiling(const FullDecimal& value) { return Round(value, 0, RoundingMode::Ceiling); }
// to at most `digits` significant digits: fewer are returned unchanged; otherwise exactly `digits`,
// the scale lowered (also below zero); std::out_of_range for digits < 1
FullDecimal RoundToPrecision(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);

// The exact integer division: the quotient truncated toward zero (scale 0) returned, the remainder
// a − b·q (the sign of a, the larger scale) written; std::domain_error for a zero divisor
FullDecimal DivRem(const FullDecimal& a, const FullDecimal& b, FullDecimal& remainder);
FullDecimal Remainder(const FullDecimal& a, const FullDecimal& b);
inline FullDecimal operator%(const FullDecimal& a, const FullDecimal& b) { return Remainder(a, b); }

// Roots and the integer power (C# FullDecimal.Roots.cs, stage 9a). The default path (no digits):
// max(19, the integer digits of the root) significant digits, half to even, never rounded left of the
// point; an exact root is exact whatever its length (Sqrt(x * x) == x, RootN(x, 1) == x), at the
// scale closest to ceil(scale / degree) within max(19, its digits) digits. The explicit path: exactly
// `digits` digits by the mode, an exact root with no more digits at the scale closest to
// ceil(scale / degree). std::out_of_range for a degree < 1, an even root of a negative value or
// digits < 1.
FullDecimal Sqrt(const FullDecimal& value);
FullDecimal Sqrt(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Cbrt(const FullDecimal& value);
FullDecimal Cbrt(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal RootN(const FullDecimal& value, int32_t degree);
FullDecimal RootN(const FullDecimal& value, int32_t degree, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
// value^exponent: exact for exponent >= 0 (scale exponent * scale, value^0 = 1), 1 / value^|exponent|
// by the default division for exponent < 0. With digits: the exact power rounded as RoundToPrecision,
// or Divide(1, value^|exponent|, digits, mode). std::domain_error for 0 to a negative power.
FullDecimal Pow(const FullDecimal& value, int32_t exponent);
FullDecimal Pow(const FullDecimal& value, int32_t exponent, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
// a floating-point exponent would silently become an int (Pow(x, 0.5) == Pow(x, 0)): pass a
// FullDecimal (Pow(x, FullDecimal::FromDouble(0.5)) or Pow(x, FullDecimal::Parse("0.5")))
template <std::floating_point T>
FullDecimal Pow(const FullDecimal& value, T exponent) = delete;
template <std::floating_point T>
FullDecimal Pow(const FullDecimal& value, T exponent, int32_t digits, RoundingMode mode = RoundingMode::HalfEven) = delete;

// The exponential, the logarithms and the fractional power (C# FullDecimal.Functions.cs, stage 9b):
// correctly rounded to exactly `digits` significant digits in every mode (the default 19, strict).
// Exact cases: Exp(0) = 1, Log(1) = 0, Log10(10^k) = k, Log2(2^k) = k (integers at scale 0, rounded
// only when longer than `digits`), Log(x, base) when it is a finite decimal (Log(8, 4) = 1.5), and
// exact powers (Pow(4, 0.5) = 2, at the scale closest to ceil(exponent * scale)). The natural
// logarithm with a precision takes the mode too: Log(x, 10) is the logarithm to base 10.
// std::out_of_range for a logarithm of a value <= 0, a base <= 0 or 1, a negative value to a
// fractional power, digits < 1; std::domain_error for 0 to a negative power; std::overflow_error
// when the result's scale leaves +-MaxScale (Exp of |x| beyond about 2.47e9).
FullDecimal Exp(const FullDecimal& value);
FullDecimal Exp(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Log(const FullDecimal& value);
FullDecimal Log(const FullDecimal& value, int32_t digits, RoundingMode mode);
FullDecimal Log(const FullDecimal& value, const FullDecimal& newBase);
FullDecimal Log(const FullDecimal& value, const FullDecimal& newBase, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Log10(const FullDecimal& value);
FullDecimal Log10(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Log2(const FullDecimal& value);
FullDecimal Log2(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
// value^exponent with a FullDecimal exponent: an integral one as the integer power, a fractional one
// exact when the result is a finite decimal, otherwise 19 digits (or `digits`) correctly rounded
FullDecimal Pow(const FullDecimal& value, const FullDecimal& exponent);
FullDecimal Pow(const FullDecimal& value, const FullDecimal& exponent, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);

// Trigonometry (radians), the inverse and hyperbolic functions, pi and e (C# FullDecimal.Trigonometry.cs,
// stages 9c and 9d): correctly rounded to exactly `digits` digits in every mode (default 19); exact only
// at the trivial points (Sin(0) = 0, Cos(0) = 1, Acos(1) = 0, Acosh(1) = 0, Atan2(0, x >= 0) = 0) at
// scale 0. std::out_of_range outside the domains (Asin / Acos |x| > 1, Acosh x < 1, Atanh |x| >= 1),
// std::overflow_error for Sinh / Cosh beyond the scale range.
FullDecimal Pi(int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal E(int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Sin(const FullDecimal& value);
FullDecimal Sin(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Cos(const FullDecimal& value);
FullDecimal Cos(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Tan(const FullDecimal& value);
FullDecimal Tan(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Asin(const FullDecimal& value);
FullDecimal Asin(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Acos(const FullDecimal& value);
FullDecimal Acos(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Atan(const FullDecimal& value);
FullDecimal Atan(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Atan2(const FullDecimal& y, const FullDecimal& x);
FullDecimal Atan2(const FullDecimal& y, const FullDecimal& x, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Sinh(const FullDecimal& value);
FullDecimal Sinh(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Cosh(const FullDecimal& value);
FullDecimal Cosh(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Tanh(const FullDecimal& value);
FullDecimal Tanh(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Asinh(const FullDecimal& value);
FullDecimal Asinh(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Acosh(const FullDecimal& value);
FullDecimal Acosh(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);
FullDecimal Atanh(const FullDecimal& value);
FullDecimal Atanh(const FullDecimal& value, int32_t digits, RoundingMode mode = RoundingMode::HalfEven);

inline FullDecimal Abs(const FullDecimal& value) { return value.IsNegative() ? -value : value; }
inline FullDecimal Max(const FullDecimal& a, const FullDecimal& b) { return FullDecimal::Compare(a, b) >= 0 ? a : b; }
inline FullDecimal Min(const FullDecimal& a, const FullDecimal& b) { return FullDecimal::Compare(a, b) <= 0 ? a : b; }

// by value: 1.5 == 1.50
inline bool operator==(const FullDecimal& a, const FullDecimal& b) { return FullDecimal::Compare(a, b) == 0; }
inline std::strong_ordering operator<=>(const FullDecimal& a, const FullDecimal& b)
{
    return FullDecimal::Compare(a, b) <=> 0;
}

std::ostream& operator<<(std::ostream& os, const FullDecimal& value);

}  // namespace fullnumerics

template <>
struct std::hash<fullnumerics::FullDecimal>
{
    size_t operator()(const fullnumerics::FullDecimal& v) const noexcept { return v.Hash(); }
};
