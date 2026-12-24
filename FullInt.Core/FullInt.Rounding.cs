using System;

namespace FullNumerics
{
    /// <summary>
    /// How a result that does not fit is rounded. The names follow the decimal arithmetic
    /// specification and Java's RoundingMode: <see cref="Up"/> is away from zero (not toward
    /// positive infinity, as in MPFR); <see cref="HalfEven"/> is the default (0).
    /// </summary>
    public enum RoundingMode
    {
        /// <summary>To the nearest; a tie to the even neighbour (banker's rounding). The default.</summary>
        HalfEven = 0,
        /// <summary>To the nearest; a tie away from zero.</summary>
        HalfUp = 1,
        /// <summary>To the nearest; a tie toward zero.</summary>
        HalfDown = 2,
        /// <summary>Toward zero (truncation).</summary>
        Down = 3,
        /// <summary>Away from zero.</summary>
        Up = 4,
        /// <summary>Toward negative infinity.</summary>
        Floor = 5,
        /// <summary>Toward positive infinity.</summary>
        Ceiling = 6,
    }

    public sealed partial class FullInt
    {
        /// <summary>
        /// dividend / divisor rounded by mode (<see cref="Divide(FullInt, FullInt)"/> and the
        /// operator / truncate, as <see cref="RoundingMode.Down"/>). DivideByZeroException for 0.
        /// </summary>
        public static FullInt Divide(FullInt dividend, FullInt divisor, RoundingMode mode)
        {
            ThrowIfNull(dividend, nameof(dividend)); ThrowIfNull(divisor, nameof(divisor));
            var r = new FullInt(0);
            _engine.divideRoundedInto(r, dividend, divisor, mode);
            return r;
        }

        /// <summary>result = dividend / divisor rounded by mode; result may be an operand.</summary>
        public static void Divide(FullInt result, FullInt dividend, FullInt divisor, RoundingMode mode)
            { ThrowIfNull(result, nameof(result)); ThrowIfNull(dividend, nameof(dividend)); ThrowIfNull(divisor, nameof(divisor)); _engine.divideRoundedInto(result, dividend, divisor, mode); }

        /// <summary>value · 10^exponent; ArgumentOutOfRangeException for a negative exponent.</summary>
        public static FullInt MultiplyByPow10(FullInt value, int exponent)
        {
            ThrowIfNull(value, nameof(value));
            var r = new FullInt(0);
            _engine.multiplyByPow10Into(r, value, exponent);
            return r;
        }

        /// <summary>result = value · 10^exponent; result may be value.</summary>
        public static void MultiplyByPow10(FullInt result, FullInt value, int exponent)
            { ThrowIfNull(result, nameof(result)); ThrowIfNull(value, nameof(value)); _engine.multiplyByPow10Into(result, value, exponent); }

        /// <summary>value / 10^exponent rounded by mode; ArgumentOutOfRangeException for a negative exponent.</summary>
        public static FullInt DivideByPow10(FullInt value, int exponent, RoundingMode mode)
        {
            ThrowIfNull(value, nameof(value));
            var r = new FullInt(0);
            _engine.divideByPow10Into(r, value, exponent, mode);
            return r;
        }

        /// <summary>result = value / 10^exponent rounded by mode; result may be value.</summary>
        public static void DivideByPow10(FullInt result, FullInt value, int exponent, RoundingMode mode)
            { ThrowIfNull(result, nameof(result)); ThrowIfNull(value, nameof(value)); _engine.divideByPow10Into(result, value, exponent, mode); }

        /// <summary>
        /// value / 2^exponent rounded by mode (the binary scaling of a float's mantissa; the shift
        /// &gt;&gt; floors, as <see cref="RoundingMode.Floor"/>); ArgumentOutOfRangeException for a
        /// negative exponent.
        /// </summary>
        public static FullInt DivideByPow2(FullInt value, int exponent, RoundingMode mode)
        {
            ThrowIfNull(value, nameof(value));
            var r = new FullInt(0);
            _engine.divideByPow2Into(r, value, exponent, mode);
            return r;
        }

        /// <summary>result = value / 2^exponent rounded by mode; result may be value.</summary>
        public static void DivideByPow2(FullInt result, FullInt value, int exponent, RoundingMode mode)
            { ThrowIfNull(result, nameof(result)); ThrowIfNull(value, nameof(value)); _engine.divideByPow2Into(result, value, exponent, mode); }

        /// <summary>
        /// The quotient by 10^exponent truncated toward zero and the remainder (the sign of value),
        /// as <see cref="DivRem(FullInt, FullInt)"/>; ArgumentOutOfRangeException for a negative exponent.
        /// </summary>
        public static (FullInt Quotient, FullInt Remainder) DivRemByPow10(FullInt value, int exponent)
        {
            ThrowIfNull(value, nameof(value));
            FullInt q = new FullInt(0), r = new FullInt(0);
            _engine.divRemByPow10Into(q, r, value, exponent);
            return (q, r);
        }

        /// <summary>
        /// quotient and remainder of value by 10^exponent, truncated; quotient and remainder must be
        /// different numbers, either may be value.
        /// </summary>
        public static void DivRemByPow10(FullInt quotient, FullInt remainder, FullInt value, int exponent)
        {
            ThrowIfNull(quotient, nameof(quotient)); ThrowIfNull(remainder, nameof(remainder)); ThrowIfNull(value, nameof(value));
            _engine.divRemByPow10Into(quotient, remainder, value, exponent);
        }
    }
}
