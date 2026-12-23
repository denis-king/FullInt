using System;

namespace FullNumerics
{
    // Number theory and exact integer roots: the results are integers (the fractional versions -
    // Sqrt, RootN, Log of a real - belong to FullDecimal). The API is fixed for 1.0.
    public sealed partial class FullInt
    {
        // ---- roots ----

        /// <summary>floor(sqrt(value)); ArgumentOutOfRangeException for a negative value.</summary>
        public static FullInt IntegerSqrt(FullInt value)
        {
            ThrowIfNull(value, nameof(value));
            if (value.IsNegative) throw new ArgumentOutOfRangeException(nameof(value), "The square root of a negative value.");
            return SquareRoot.Root(value, out _, wantRemainder: false);
        }

        /// <summary>floor(sqrt(value)) and value - Root²; ArgumentOutOfRangeException for a negative value.</summary>
        public static (FullInt Root, FullInt Remainder) IntegerSqrtRem(FullInt value)
        {
            ThrowIfNull(value, nameof(value));
            if (value.IsNegative) throw new ArgumentOutOfRangeException(nameof(value), "The square root of a negative value.");
            var root = SquareRoot.Root(value, out var remainder, wantRemainder: true);
            return (root, remainder!);
        }

        /// <summary>
        /// The degree-th root truncated toward zero; a negative value only for an odd degree.
        /// ArgumentOutOfRangeException for degree &lt;= 0 or a negative value with an even degree.
        /// </summary>
        public static FullInt IntegerRoot(FullInt value, int degree)
        {
            ThrowIfNull(value, nameof(value));
            CheckRoot(value, degree);
            return Roots.Root(value, degree, out _, false);
        }

        /// <summary>The root of <see cref="IntegerRoot"/> and value - Root^degree (the sign of value).</summary>
        public static (FullInt Root, FullInt Remainder) IntegerRootRem(FullInt value, int degree)
        {
            ThrowIfNull(value, nameof(value));
            CheckRoot(value, degree);
            var root = Roots.Root(value, degree, out var remainder, true);
            return (root, remainder!);
        }

        private static void CheckRoot(FullInt value, int degree)
        {
            if (degree <= 0) throw new ArgumentOutOfRangeException(nameof(degree), "The degree must be positive.");
            if (value.IsNegative && (degree & 1) == 0) throw new ArgumentOutOfRangeException(nameof(value), "An even root of a negative value.");
        }

        /// <summary>True when value = a² for an integer a (0 and 1 too); false for a negative value.</summary>
        public static bool IsPerfectSquare(FullInt value)
        {
            ThrowIfNull(value, nameof(value));
            return SquareRoot.IsSquare(value);
        }

        /// <summary>True when value = a^k for integers a and k &gt;= 2 (0, 1 and -1 too).</summary>
        public static bool IsPerfectPower(FullInt value) { ThrowIfNull(value, nameof(value)); return Roots.IsPerfectPower(value); }

        // ---- divisors ----

        /// <summary>The greatest common divisor, at least 0; GreatestCommonDivisor(0, 0) is 0 (as BigInteger).</summary>
        public static FullInt GreatestCommonDivisor(FullInt left, FullInt right) { ThrowIfNull(left, nameof(left)); ThrowIfNull(right, nameof(right)); return Gcd.Of(left, right); }

        /// <summary>The least common multiple, at least 0; 0 when either is 0.</summary>
        public static FullInt LeastCommonMultiple(FullInt left, FullInt right)
        {
            ThrowIfNull(left, nameof(left)); ThrowIfNull(right, nameof(right));
            if (left.IsZero || right.IsZero) return new FullInt();
            return Abs(left) / Gcd.Of(left, right) * Abs(right);
        }

        /// <summary>
        /// Gcd (at least 0) and X, Y with left·X + right·Y = Gcd. The pair is canonical: for right ≠ 0,
        /// X in (-m/2, m/2] with m = |right| / Gcd (so |X| &lt;= |right| / (2·Gcd)); for right = 0,
        /// X = Sign(left), Y = 0.
        /// </summary>
        public static (FullInt Gcd, FullInt X, FullInt Y) ExtendedGcd(FullInt left, FullInt right) { ThrowIfNull(left, nameof(left)); ThrowIfNull(right, nameof(right)); return ExtendedGcdImpl.Of(left, right); }

        // ---- modular ----

        /// <summary>
        /// value^exponent mod modulus, as BigInteger.ModPow: the result has the sign of value;
        /// ArgumentOutOfRangeException for a negative exponent, DivideByZeroException for modulus 0.
        /// </summary>
        public static FullInt ModPow(FullInt value, FullInt exponent, FullInt modulus)
        {
            ThrowIfNull(value, nameof(value)); ThrowIfNull(exponent, nameof(exponent)); ThrowIfNull(modulus, nameof(modulus));
            if (exponent.IsNegative) throw new ArgumentOutOfRangeException(nameof(exponent), "The exponent must be non-negative.");
            if (modulus.IsZero) throw new DivideByZeroException();
            return ModPower.Of(value, exponent, modulus);
        }

        /// <summary>
        /// x in [0, |modulus|) with value·x ≡ 1 (mod modulus); ArithmeticException when there is
        /// none (gcd ≠ 1), DivideByZeroException for modulus 0.
        /// </summary>
        public static FullInt ModInverse(FullInt value, FullInt modulus)
        {
            ThrowIfNull(value, nameof(value)); ThrowIfNull(modulus, nameof(modulus));
            if (modulus.IsZero) throw new DivideByZeroException();
            return ExtendedGcdImpl.Inverse(value, modulus) ?? throw new ArithmeticException("value has no inverse modulo modulus.");
        }

        /// <summary>The inverse of <see cref="ModInverse"/>; false when there is none. DivideByZeroException for modulus 0.</summary>
        public static bool TryModInverse(FullInt value, FullInt modulus, out FullInt result)
        {
            ThrowIfNull(value, nameof(value)); ThrowIfNull(modulus, nameof(modulus));
            if (modulus.IsZero) throw new DivideByZeroException();
            var inverse = ExtendedGcdImpl.Inverse(value, modulus);
            result = inverse ?? new FullInt(0);
            return inverse != null;
        }

        /// <summary>The Jacobi symbol (a/n): -1, 0 or 1; ArgumentOutOfRangeException unless n is odd and positive.</summary>
        public static int JacobiSymbol(FullInt a, FullInt n)
        {
            ThrowIfNull(a, nameof(a)); ThrowIfNull(n, nameof(n));
            if (n.IsNegative || n.IsZero || n.IsEven) throw new ArgumentOutOfRangeException(nameof(n), "n must be odd and positive.");
            return Primes.Jacobi(a, n);
        }

        // ---- combinatorics ----

        /// <summary>n!; ArgumentOutOfRangeException for n &lt; 0.</summary>
        public static FullInt Factorial(int n)
        {
            if (n < 0) throw new ArgumentOutOfRangeException(nameof(n), "n must be non-negative.");
            return Combinatorics.Factorial(n);
        }

        /// <summary>The binomial coefficient C(n, k); 0 for k &lt; 0 or k &gt; n; ArgumentOutOfRangeException for n &lt; 0.</summary>
        public static FullInt Binomial(FullInt n, int k)
        {
            ThrowIfNull(n, nameof(n));
            if (n.IsNegative) throw new ArgumentOutOfRangeException(nameof(n), "n must be non-negative.");
            return Combinatorics.Binomial(n, k);
        }

        // ---- primes ----

        /// <summary>
        /// True when value is a probable prime (false below 2): Baillie-PSW - trial division, a strong
        /// test to base 2 and a strong Lucas test. No composite is known to pass; below 2^64 the
        /// answer is exact.
        /// </summary>
        public static bool IsProbablePrime(FullInt value) { ThrowIfNull(value, nameof(value)); return Primes.IsProbablePrime(value, 0); }

        /// <summary><see cref="IsProbablePrime(FullInt)"/> and extra strong tests to bases drawn from a generator seeded by the value (deterministic); ArgumentOutOfRangeException for rounds &lt; 0.</summary>
        public static bool IsProbablePrime(FullInt value, int rounds)
        {
            ThrowIfNull(value, nameof(value));
            if (rounds < 0) throw new ArgumentOutOfRangeException(nameof(rounds), "rounds must be non-negative.");
            return Primes.IsProbablePrime(value, rounds);
        }

        /// <summary>The smallest probable prime above value.</summary>
        public static FullInt NextProbablePrime(FullInt value) { ThrowIfNull(value, nameof(value)); return Primes.Next(value); }

        // GetDecimalDigitCount: FullInt.DecimalDigits.cs
    }
}
