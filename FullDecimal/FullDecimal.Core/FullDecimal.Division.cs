using System;

namespace FullNumerics
{
    // The exact integer division (design §3.2, A1): the quotient truncated toward zero (scale 0),
    // the remainder a − b·q with the sign of a and the larger of the two scales. Independent of any
    // precision. The rounded division (operator /, Divide with digits) is in FullDecimal.Divide.cs.
    public readonly partial struct FullDecimal
    {
        /// <summary>
        /// The integer quotient truncated toward zero (scale 0) and the remainder (the sign of left,
        /// the larger scale): 7.5 and 2 give 3 and 1.5. DivideByZeroException for a zero divisor.
        /// </summary>
        public static (FullDecimal Quotient, FullDecimal Remainder) DivRem(FullDecimal left, FullDecimal right)
        {
            DivRemCore(in left, in right, wantQuotient: true, out FullDecimal q, out FullDecimal r);
            return (q, r);
        }

        /// <summary>left − right·q with q the integer quotient truncated toward zero: the sign of left, the larger scale.</summary>
        public static FullDecimal Remainder(FullDecimal left, FullDecimal right)
        {
            DivRemCore(in left, in right, wantQuotient: false, out _, out FullDecimal r);
            return r;
        }

        /// <inheritdoc cref="Remainder(FullDecimal, FullDecimal)"/>
        public static FullDecimal operator %(FullDecimal left, FullDecimal right) => Remainder(left, right);

        private static void DivRemCore(in FullDecimal a, in FullDecimal b, bool wantQuotient, out FullDecimal quotient, out FullDecimal remainder)
        {
            if (b.IsZero) throw new DivideByZeroException();
            int sa = a.Scale, sb = b.Scale, s = sa > sb ? sa : sb;
            bool na = a.IsNegative, nq = na != b.IsNegative;
            if (a._big is null && b._big is null && a._hi == 0 && b._hi == 0 && sa == sb)
            {
                // one word each, the same scale: plain division
                ulong q = a._lo / b._lo, r = a._lo - q * b._lo;
                quotient = new FullDecimal(0, q, nq, 0);
                remainder = new FullDecimal(0, r, na, s);
                return;
            }
            if (CompareMagnitudes(in a, in b) < 0)
            {
                // |a| < |b|: the quotient is 0 and the remainder a itself, at the larger scale (exact:
                // a's scale is raised, never lowered); no alignment of b
                quotient = default;
                remainder = sa == s ? a : Round(a, s, RoundingMode.Down);
                return;
            }
            // |a| ≥ |b|: the quotient has about (a's digits aligned) − (b's digits) digits
            CheckDigits(a.Precision + (s - sa));
            FullInt ma = a.MantissaRef(), mb = b.MantissaRef();
            if (sa < s) ma = FullInt.MultiplyByPow10(ma, s - sa);
            if (sb < s) mb = FullInt.MultiplyByPow10(mb, s - sb);
            FullInt qi;
            FullInt ri;
            if (wantQuotient) (qi, ri) = FullInt.DivRem(ma, mb);
            else { ri = ma % mb; qi = FullInt.Zero; }
            quotient = FromMantissa(qi, 0, copy: false);
            remainder = FromMantissa(ri, s, copy: false);
        }
    }
}
