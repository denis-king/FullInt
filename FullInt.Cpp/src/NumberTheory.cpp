// Number theory and exact integer roots: the API of 1.0 (FullInt.h); the bodies come in
// 1.0.0-preview.3 - until then std::logic_error. The arguments are checked already, as C#.
#include <fullnumerics/FullInt.h>

#include <stdexcept>
#include <string>

namespace fullnumerics
{

[[noreturn]] static void NotYet(const char* name)
{
    throw std::logic_error(std::string("fullnumerics::") + name + ": coming in 1.0.0-preview.3");
}

static void CheckRoot(const FullInt& value, int degree)
{
    if (degree <= 0) throw std::out_of_range("The degree must be positive.");
    if (value.IsNegative() && (degree & 1) == 0) throw std::out_of_range("An even root of a negative value.");
}

FullInt IntegerSqrt(const FullInt& value)
{
    if (value.IsNegative()) throw std::out_of_range("The square root of a negative value.");
    NotYet("IntegerSqrt");
}

FullInt IntegerSqrtRem(const FullInt& value, FullInt& /*remainder*/)
{
    if (value.IsNegative()) throw std::out_of_range("The square root of a negative value.");
    NotYet("IntegerSqrtRem");
}

FullInt IntegerRoot(const FullInt& value, int degree)
{
    CheckRoot(value, degree);
    NotYet("IntegerRoot");
}

FullInt IntegerRootRem(const FullInt& value, int degree, FullInt& /*remainder*/)
{
    CheckRoot(value, degree);
    NotYet("IntegerRootRem");
}

bool IsPerfectSquare(const FullInt& value)
{
    if (value.IsNegative()) return false;
    NotYet("IsPerfectSquare");
}

bool IsPerfectPower(const FullInt& /*value*/) { NotYet("IsPerfectPower"); }
FullInt GreatestCommonDivisor(const FullInt& /*left*/, const FullInt& /*right*/) { NotYet("GreatestCommonDivisor"); }
FullInt LeastCommonMultiple(const FullInt& /*left*/, const FullInt& /*right*/) { NotYet("LeastCommonMultiple"); }
FullInt ExtendedGcd(const FullInt& /*left*/, const FullInt& /*right*/, FullInt& /*x*/, FullInt& /*y*/) { NotYet("ExtendedGcd"); }

FullInt ModPow(const FullInt& /*value*/, const FullInt& exponent, const FullInt& modulus)
{
    if (exponent.IsNegative()) throw std::out_of_range("The exponent must be non-negative.");
    if (modulus.IsZero()) throw std::domain_error("division by zero");
    NotYet("ModPow");
}

FullInt ModInverse(const FullInt& /*value*/, const FullInt& modulus)
{
    if (modulus.IsZero()) throw std::domain_error("division by zero");
    NotYet("ModInverse");
}

bool TryModInverse(const FullInt& /*value*/, const FullInt& modulus, FullInt& /*result*/)
{
    if (modulus.IsZero()) throw std::domain_error("division by zero");
    NotYet("TryModInverse");
}

int JacobiSymbol(const FullInt& /*a*/, const FullInt& n)
{
    if (n.IsNegative() || n.IsZero() || n.IsEven()) throw std::invalid_argument("n must be odd and positive.");
    NotYet("JacobiSymbol");
}

FullInt Factorial(int n)
{
    if (n < 0) throw std::out_of_range("n must be non-negative.");
    NotYet("Factorial");
}

FullInt Binomial(const FullInt& n, int /*k*/)
{
    if (n.IsNegative()) throw std::out_of_range("n must be non-negative.");
    NotYet("Binomial");
}

bool IsProbablePrime(const FullInt& /*value*/, int rounds)
{
    if (rounds < 0) throw std::out_of_range("rounds must be non-negative.");
    NotYet("IsProbablePrime");
}

FullInt NextProbablePrime(const FullInt& /*value*/) { NotYet("NextProbablePrime"); }

int64_t FullInt::GetDecimalDigitCount() const { NotYet("GetDecimalDigitCount"); }

}  // namespace fullnumerics
