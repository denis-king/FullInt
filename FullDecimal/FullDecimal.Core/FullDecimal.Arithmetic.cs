using System;
using System.Runtime.CompilerServices;

namespace FullNumerics
{
    // + − ×: exact (design D1); result scales by §2.5 (+ −: the larger, ×: the sum).
    //
    // The compact operators follow the hot path rules of §2.2: one return point (the slow path's
    // result is taken apart into the same locals), a straight-line constructor, the slow paths not
    // inlined and taking the operands `in`. With several struct returns the .NET 8 JIT merges them
    // through a temporary in memory and the reload stalls: about twice the cost (stage 1a, §18).
    public readonly partial struct FullDecimal
    {
        /// <summary>The value with the opposite sign (zero stays zero, its scale kept).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static FullDecimal operator -(FullDecimal value)
        {
            FullInt? big = value._big is null ? null : -value._big;
            int ss = value._big is null ? value._ss ^ ((value._lo | value._hi) != 0 ? 1 : 0) : value._ss;
            return new FullDecimal(big, value._lo, value._hi, ss);
        }

        /// <summary>The value itself.</summary>
        public static FullDecimal operator +(FullDecimal value) => value;

        /// <summary>−value.</summary>
        public static FullDecimal Negate(FullDecimal value) => -value;

        /// <summary>value + 1 (the scale kept: 1.50 becomes 2.50).</summary>
        public static FullDecimal operator ++(FullDecimal value) => value + One;

        /// <summary>value − 1 (the scale kept).</summary>
        public static FullDecimal operator --(FullDecimal value) => value - One;

        /// <summary>|value| (the scale kept).</summary>
        public static FullDecimal Abs(FullDecimal value) => value.IsNegative ? -value : value;

        /// <summary>left + right, exact; the scale of the result is the larger of the two.</summary>
        public static FullDecimal Add(FullDecimal left, FullDecimal right) => left + right;

        /// <summary>left − right, exact; the scale of the result is the larger of the two.</summary>
        public static FullDecimal Subtract(FullDecimal left, FullDecimal right) => left - right;

        /// <summary>left × right, exact; the scale of the result is the sum of the two.</summary>
        public static FullDecimal Multiply(FullDecimal left, FullDecimal right) => left * right;

        /// <summary>left − right, exact; the scale of the result is the larger of the two.</summary>
        public static FullDecimal operator -(FullDecimal left, FullDecimal right) => left + (-right);

        // ---------------------------------------------------------------- rounded (design O15)

        /// <summary>
        /// left + right rounded by the mode to at most <paramref name="digits"/> significant digits
        /// (RoundToPrecision of the exact sum); an operand far below the other's last kept digit costs
        /// nothing (1E+1000000 + 1E-1000000 to 10 digits does not build the exact sum).
        /// </summary>
        public static FullDecimal Add(FullDecimal left, FullDecimal right, int digits, RoundingMode mode = RoundingMode.HalfEven)
        {
            CheckMode(mode);
            if (digits < 1) throw new ArgumentOutOfRangeException(nameof(digits), "digits must be at least 1.");
            if (!left.IsZero && !right.IsZero)
            {
                long el = left.Precision - 1 - left.Scale, er = right.Precision - 1 - right.Scale;
                if (el > er) right = Sticky(in right, er, in left, el, digits);
                else if (er > el) left = Sticky(in left, el, in right, er, digits);
            }
            else if (!left.IsZero || !right.IsZero)
            {
                // a zero operand: the sum is the other at the larger scale, which may add far more zeros
                // than `digits` keeps; those are rounded away without being built
                FullDecimal o = left.IsZero ? right : left;
                long s = Math.Max(left.Scale, right.Scale);
                if (o.Precision + (s - o.Scale) > digits)
                {
                    if (o.Precision > digits) return RoundToPrecision(o, digits, mode);
                    int pad = digits - (int)o.Precision;
                    return pad == 0 ? o : FromMantissa(FullInt.MultiplyByPow10(o.MantissaRef(), pad), CheckScale((long)o.Scale + pad), copy: false);
                }
            }
            return RoundToPrecision(left + right, digits, mode);
        }

        /// <summary>left − right rounded by the mode to at most <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Subtract(FullDecimal left, FullDecimal right, int digits, RoundingMode mode = RoundingMode.HalfEven) =>
            Add(left, -right, digits, mode);

        /// <summary>left × right rounded by the mode to at most <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Multiply(FullDecimal left, FullDecimal right, int digits, RoundingMode mode = RoundingMode.HalfEven)
        {
            CheckMode(mode);
            if (digits < 1) throw new ArgumentOutOfRangeException(nameof(digits), "digits must be at least 1.");
            return RoundToPrecision(left * right, digits, mode);
        }

        // The smaller operand, when its leading digit lies below both the larger one's last digit and
        // two places below the rounding position, decides only the direction: any value of its sign
        // in that gap rounds alike. It is replaced by ±10^x with x = min(−scale(big) − 1, ebig −
        // digits − 3), so the exact sum stays as long as the larger operand plus `digits`.
        private static FullDecimal Sticky(in FullDecimal small, long esmall, in FullDecimal big, long ebig, int digits)
        {
            long x = Math.Min(-(long)big.Scale - 1, ebig - digits - 3);
            if (esmall >= x) return small;
            return new FullDecimal(0, 1, small.IsNegative, (int)-x);   // −x lies within the scales of the two
        }

        /// <summary>left + right, exact; the scale of the result is the larger of the two.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static FullDecimal operator +(FullDecimal left, FullDecimal right)
        {
            ulong lo = 0, hi = 0;
            int ss = 0;
            int path = 2;                                   // 0: done, 1: far alignment, 2: big
            if (left._big is null && right._big is null)
            {
                ulong ah = left._hi, al = left._lo, bh = right._hi, bl = right._lo;
                int sa = left._ss >> 1, sb = right._ss >> 1, s = sa;
                bool fits = true;
                if (sa != sb)
                {
                    // up to 19 digits: one multiplication, inlined; more: out of line
                    long diff = (long)sb - sa;
                    if (diff > 0)
                    {
                        if (diff > 19) { fits = false; path = 1; }
                        else if ((ah | al) != 0) fits = Compact96.Mul96By64(ref ah, ref al, Compact96.Pow10[diff]);
                        s = sb;
                    }
                    else if (diff < -19) { fits = false; path = 1; }
                    else if ((bh | bl) != 0) fits = Compact96.Mul96By64(ref bh, ref bl, Compact96.Pow10[-diff]);
                }
                if (fits)
                {
                    int na = left._ss & 1, nb = right._ss & 1, neg;
                    if (na == nb)
                    {
                        lo = al + bl;
                        hi = ah + bh + (lo < al ? 1UL : 0UL);
                        neg = na;
                        if (hi <= Compact96.U32) path = 0;
                    }
                    else
                    {
                        bool ge = ah > bh || (ah == bh && al >= bl);
                        ulong xh = ge ? ah : bh, xl = ge ? al : bl, yh = ge ? bh : ah, yl = ge ? bl : al;
                        lo = xl - yl;
                        hi = xh - yh - (xl < yl ? 1UL : 0UL);
                        neg = ge ? na : nb;
                        path = 0;
                    }
                    ss = (s << 1) | (neg & ((hi | lo) != 0 ? 1 : 0));
                }
            }
            FullInt? big = null;
            if (path != 0)
            {
                FullDecimal r = path == 1 ? AddFar(in left, in right) : AddBig(in left, in right);
                big = r._big; lo = r._lo; hi = r._hi; ss = r._ss;
            }
            return new FullDecimal(big, lo, (uint)hi, ss);
        }

        // both compact, the scales more than 19 apart: still compact when the aligned value fits
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static FullDecimal AddFar(in FullDecimal a, in FullDecimal b)
        {
            ulong ah = a._hi, al = a._lo, bh = b._hi, bl = b._lo;
            int sa = a.Scale, sb = b.Scale;
            if (sb > sa)
            {
                if ((ah | al) != 0 && !Compact96.MulPow10(ref ah, ref al, (long)sb - sa)) return AddBig(in a, in b);
            }
            else if ((bh | bl) != 0 && !Compact96.MulPow10(ref bh, ref bl, (long)sa - sb)) return AddBig(in a, in b);
            int s = sa > sb ? sa : sb;
            return new FullDecimal(ah, al, (a._ss & 1) != 0, s) + new FullDecimal(bh, bl, (b._ss & 1) != 0, s);
        }

        // the general case through FullInt: align (MultiplyByPow10), add
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static FullDecimal AddBig(in FullDecimal a, in FullDecimal b)
        {
            int sa = a.Scale, sb = b.Scale, s = sa > sb ? sa : sb;
            CheckDigits(Math.Max(a.IsZero ? 0 : a.Precision + (s - sa), b.IsZero ? 0 : b.Precision + (s - sb)) + 1);
            FullInt ma = a.MantissaRef(), mb = b.MantissaRef();
            // a zero needs no alignment (and must not build 10^k for a far scale)
            if (sa < sb && !ma.IsZero) ma = FullInt.MultiplyByPow10(ma, sb - sa);
            else if (sb < sa && !mb.IsZero) mb = FullInt.MultiplyByPow10(mb, sa - sb);
            return FromMantissa(ma + mb, s, copy: false);
        }

        /// <summary>left × right, exact; the scale of the result is the sum of the two.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static FullDecimal operator *(FullDecimal left, FullDecimal right)
        {
            ulong lo = 0, hi = 0;
            int ss = 0;
            bool done = false;
            if (left._big is null && right._big is null)
            {
                int s = CheckScale((long)(left._ss >> 1) + (right._ss >> 1));
                if ((left._hi | right._hi) == 0)
                {
                    hi = FullHelper.BigMul(left._lo, right._lo, out lo);
                    done = hi <= Compact96.U32;
                }
                else if (left._hi == 0 || right._hi == 0)
                {
                    hi = left._hi | (ulong)right._hi;
                    lo = left._hi != 0 ? left._lo : right._lo;
                    done = Compact96.Mul96By64(ref hi, ref lo, left._hi != 0 ? right._lo : left._lo);
                }
                ss = (s << 1) | ((left._ss ^ right._ss) & 1 & ((hi | lo) != 0 ? 1 : 0));
            }
            FullInt? big = null;
            if (!done)
            {
                FullDecimal r = MultiplyBig(in left, in right);
                big = r._big; lo = r._lo; hi = r._hi; ss = r._ss;
            }
            return new FullDecimal(big, lo, (uint)hi, ss);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static FullDecimal MultiplyBig(in FullDecimal a, in FullDecimal b)
        {
            int s = CheckScale((long)a.Scale + b.Scale);
            CheckDigits(a.Precision + b.Precision);
            return FromMantissa(a.MantissaRef() * b.MantissaRef(), s, copy: false);
        }
    }
}
