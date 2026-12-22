// FullDecimal: arbitrary-precision decimal numbers on FullInt (docs/FULLDECIMAL_DESIGN.md).
//
// The C# version (FullDecimal/FullDecimal.Core) is master; this is its semantic mirror (design
// §2.4): the same values, results, rules and text, not the same layout. value = mantissa ×
// 10^(−scale), the sign in the mantissa. No compact / big split: C++ FullInt keeps small values
// inline already.
//
// Rules (stage 4): + − × exact (scale: the larger / the sum); trailing zeros kept (1.50 has scale
// 2) and equal by value to the shorter form; zero has no sign; the scale is checked against
// ±MaxScale (std::overflow_error, C# OverflowException); compare by sign, then the adjusted
// exponent, only then aligned (D5); the hash (m mod p)·(10⁻¹)^scale mod p, p = 2^61 − 1 (§3.5).
#pragma once

#include <fullnumerics/FullInt.h>
#include <fullnumerics/Version.h>

#include <compare>
#include <concepts>
#include <cstdint>
#include <iosfwd>
#include <string>
#include <string_view>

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
    size_t Hash() const noexcept;

    static int32_t CheckScale(int64_t scale);

private:
    FullInt mantissa_;
    int32_t scale_ = 0;
};

// exact; + −: the larger scale, ×: the sum of the scales
FullDecimal operator+(const FullDecimal& a, const FullDecimal& b);
FullDecimal operator-(const FullDecimal& a, const FullDecimal& b);
FullDecimal operator*(const FullDecimal& a, const FullDecimal& b);
FullDecimal operator-(const FullDecimal& a);
inline FullDecimal operator+(const FullDecimal& a) { return a; }

// in place for hot loops (result may be an operand)
void Add(FullDecimal& result, const FullDecimal& a, const FullDecimal& b);
void Subtract(FullDecimal& result, const FullDecimal& a, const FullDecimal& b);
void Multiply(FullDecimal& result, const FullDecimal& a, const FullDecimal& b);

inline FullDecimal& operator+=(FullDecimal& a, const FullDecimal& b) { Add(a, a, b); return a; }
inline FullDecimal& operator-=(FullDecimal& a, const FullDecimal& b) { Subtract(a, a, b); return a; }
inline FullDecimal& operator*=(FullDecimal& a, const FullDecimal& b) { Multiply(a, a, b); return a; }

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
