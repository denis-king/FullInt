using System;
using System.Collections.Generic;

namespace FullNumerics
{
    // The rest of GMP's integer functions of everyday use (preview.3): the exact quotient, the
    // Kronecker symbol, the previous prime, Fibonacci and Lucas numbers, the primorial, a factor
    // removed with its multiplicity, the remainders of the rounded divisions, divisibility and the
    // Hamming distance. Each one says which mpz function it answers.
    public sealed partial class FullInt
    {
        /// <summary>
        /// The quotient of an exact division (mpz_divexact): <paramref name="divisor"/> must divide
        /// <paramref name="dividend"/>; otherwise the result is unspecified (no check is made: that is
        /// what makes it quicker than /). DivideByZeroException for divisor 0.
        /// </summary>
        public static FullInt DivExact(FullInt dividend, FullInt divisor)
        {
            ThrowIfNull(dividend, nameof(dividend)); ThrowIfNull(divisor, nameof(divisor));
            if (divisor.IsZero) throw new DivideByZeroException();
            return ExactDivision.Divide(dividend, divisor);
        }

        /// <summary>
        /// The Kronecker symbol (a/n), -1, 0 or 1 (mpz_kronecker): the Jacobi symbol extended to every
        /// n - an even n through (a/2), a negative n through (a/-1), (a/0) = 1 for a = ±1, else 0.
        /// </summary>
        public static int KroneckerSymbol(FullInt a, FullInt n)
        {
            ThrowIfNull(a, nameof(a)); ThrowIfNull(n, nameof(n));
            return Primes.Kronecker(a, n);
        }

        /// <summary>
        /// The largest probable prime below value (mpz_prevprime), by the test of IsProbablePrime;
        /// ArgumentOutOfRangeException for value &lt;= 2 (no prime below).
        /// </summary>
        public static FullInt PrevProbablePrime(FullInt value)
        {
            ThrowIfNull(value, nameof(value));
            if (value <= 2) throw new ArgumentOutOfRangeException(nameof(value), "There is no prime below value.");
            return Primes.Prev(value);
        }

        /// <summary>The Fibonacci number F(n), F(0) = 0, F(1) = 1 (mpz_fib_ui); ArgumentOutOfRangeException for n &lt; 0.</summary>
        public static FullInt Fibonacci(int n)
        {
            if (n < 0) throw new ArgumentOutOfRangeException(nameof(n), "n must be non-negative.");
            return Combinatorics.Fibonacci(n, out _);
        }

        /// <summary>The Lucas number L(n), L(0) = 2, L(1) = 1 (mpz_lucnum_ui); ArgumentOutOfRangeException for n &lt; 0.</summary>
        public static FullInt Lucas(int n)
        {
            if (n < 0) throw new ArgumentOutOfRangeException(nameof(n), "n must be non-negative.");
            var f = Combinatorics.Fibonacci(n, out var next);   // L(n) = 2·F(n + 1) - F(n)
            return (next << 1) - f;
        }

        /// <summary>The product of the primes up to n (mpz_primorial_ui), 1 below 2; ArgumentOutOfRangeException for n &lt; 0.</summary>
        public static FullInt Primorial(int n)
        {
            if (n < 0) throw new ArgumentOutOfRangeException(nameof(n), "n must be non-negative.");
            return Combinatorics.Primorial(n);
        }

        /// <summary>
        /// The value without the factor: value / factor^Count with Count the largest such power that
        /// divides it (mpz_remove); 0 gives (0, 0). ArgumentOutOfRangeException for factor 0 or ±1.
        /// </summary>
        public static (FullInt Value, long Count) RemoveFactor(FullInt value, FullInt factor)
        {
            ThrowIfNull(value, nameof(value)); ThrowIfNull(factor, nameof(factor));
            if (factor.IsZero || Abs(factor).IsOne)
                throw new ArgumentOutOfRangeException(nameof(factor), "factor must not be 0, 1 or -1.");
            return ExactDivision.Remove(value, factor);
        }

        /// <summary>
        /// The remainder of the division rounded by the mode: dividend - divisor·Divide(dividend,
        /// divisor, mode) (mpz_fdiv_r for Floor, mpz_cdiv_r for Ceiling, mpz_tdiv_r for Down).
        /// </summary>
        public static FullInt Remainder(FullInt dividend, FullInt divisor, RoundingMode mode)
        {
            ThrowIfNull(dividend, nameof(dividend)); ThrowIfNull(divisor, nameof(divisor));
            return DivRem(dividend, divisor, mode).Remainder;
        }

        /// <summary>
        /// The quotient rounded by the mode and its remainder, dividend = Quotient·divisor + Remainder
        /// (mpz_fdiv_qr for Floor, mpz_cdiv_qr for Ceiling, mpz_tdiv_qr for Down).
        /// </summary>
        public static (FullInt Quotient, FullInt Remainder) DivRem(FullInt dividend, FullInt divisor, RoundingMode mode)
        {
            ThrowIfNull(dividend, nameof(dividend)); ThrowIfNull(divisor, nameof(divisor));
            var q = Divide(dividend, divisor, mode);
            return (q, dividend - q * divisor);
        }

        /// <summary>
        /// Whether divisor divides value (mpz_divisible_p): 0 is divisible by everything, and only 0
        /// by 0.
        /// </summary>
        public static bool IsDivisible(FullInt value, FullInt divisor)
        {
            ThrowIfNull(value, nameof(value)); ThrowIfNull(divisor, nameof(divisor));
            if (divisor.IsZero) return value.IsZero;
            if (value.IsZero) return true;
            long tz = (long)TrailingZeroCount(divisor);
            if ((long)TrailingZeroCount(value) < tz) return false;   // the factors of 2 decide first
            if (divisor.MagnitudeBitLength() - tz <= 64)
            {
                ulong odd = (ulong)(Abs(divisor) >> (int)tz);
                return odd == 1 || DivRem(null, Abs(value), odd) == 0;
            }
            return (value % divisor).IsZero;
        }

        /// <summary>
        /// The bits in which a and b differ in two's complement (mpz_hamdist): PopCount(a ^ b) for
        /// operands of one sign; long.MaxValue when the signs differ (infinitely many bits differ).
        /// </summary>
        public static long HammingDistance(FullInt a, FullInt b)
        {
            ThrowIfNull(a, nameof(a)); ThrowIfNull(b, nameof(b));
            if (a.IsNegative != b.IsNegative) return long.MaxValue;
            return (long)PopCount(a ^ b);   // non-negative: one sign
        }
    }

    // DivExact and RemoveFactor
    internal static class ExactDivision
    {
        // q = a / b, exact: the common factors of 2 shifted out; a one-word odd divisor by Hensel's
        // division (word by word from the low end, one product per word, no quotient estimate);
        // longer, the quotient-only division
        internal static FullInt Divide(FullInt a, FullInt b)
        {
            if (a.IsZero) return new FullInt(0);
            bool negative = a.IsNegative != b.IsNegative;
            int tz = (int)(long)FullInt.TrailingZeroCount(b);
            var ma = FullInt.Abs(a) >> tz;
            var mb = FullInt.Abs(b) >> tz;
            FullInt q;
            if (mb.MagnitudeBitLength() <= 64)
            {
                ulong d = (ulong)mb;
                q = d == 1 ? ma : Hensel1(ma, d);
            }
            else q = ma / mb;
            return negative ? -q : q;
        }

        // the inverse of an odd d modulo 2^64 by Newton: x = d is right to 3 bits, each step doubles
        internal static ulong InverseWord(ulong d)
        {
            ulong x = d;
            for (int i = 0; i < 5; i++) x *= 2 - d * x;
            return x;
        }

        private static FullInt Hensel1(FullInt a, ulong d)
        {
            var w = a.ToWords(WordOrder.LeastSignificantFirst);
            ulong inv = InverseWord(d), borrow = 0;
            var q = new ulong[w.Length];
            for (int i = 0; i < w.Length; i++)
            {
                // r = w[i] - borrow; q = r·d^-1; the high word of q·d is the borrow into the next word
                ulong r = w[i] - borrow;
                ulong carry = w[i] < borrow ? 1UL : 0UL;
                ulong qi = r * inv;
                q[i] = qi;
                borrow = FullHelper.BigMul(qi, d, out _) + carry;
            }
            return FullInt.FromWords(q, WordOrder.LeastSignificantFirst);
        }

        // value / f^count by squaring: f, f^2, f^4, ... while each divides, then back down
        internal static (FullInt Value, long Count) Remove(FullInt value, FullInt factor)
        {
            if (value.IsZero) return (new FullInt(0), 0);
            var f = FullInt.Abs(factor);
            if (f.MagnitudeBitLength() - 1 == (long)FullInt.TrailingZeroCount(f))   // a power of two: a shift
            {
                long k = (long)FullInt.TrailingZeroCount(f), tz = (long)FullInt.TrailingZeroCount(value);
                long count0 = tz / k;
                var r0 = value >> (int)(count0 * k);
                return (factor.IsNegative && (count0 & 1) != 0 ? -r0 : r0, count0);
            }
            var powers = new List<FullInt> { f };
            var v = value;
            long count = 0;
            // up: divide by f^(2^i) while it divides
            while (true)
            {
                var p = powers[powers.Count - 1];
                var (qq, rr) = FullInt.DivRem(v, p);
                if (!rr.IsZero) break;
                v = qq;
                count += 1L << (powers.Count - 1);
                if (p.MagnitudeBitLength() * 2 > v.MagnitudeBitLength() + 1) break;
                powers.Add(p * p);
            }
            // down: the smaller powers once each
            for (int i = powers.Count - 1; i >= 0; i--)
            {
                var (qq, rr) = FullInt.DivRem(v, powers[i]);
                if (rr.IsZero) { v = qq; count += 1L << i; i++; }   // the same power may divide again
            }
            if (factor.IsNegative && (count & 1) != 0) v = -v;
            return (v, count);
        }
    }
}
