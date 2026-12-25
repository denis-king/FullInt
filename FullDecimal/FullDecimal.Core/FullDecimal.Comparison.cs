using System;

namespace FullNumerics
{
    // Comparison by value (D6: 1.5 == 1.50; zeros of any scale are equal) and the hash of §3.5.
    public readonly partial struct FullDecimal : IComparable, IComparable<FullDecimal>, IEquatable<FullDecimal>
    {
        /// <summary>−1, 0 or 1 as left is below, equal to or above right, by value.</summary>
        public static int Compare(FullDecimal left, FullDecimal right)
        {
            // D5: by sign, then by the adjusted exponent (digits − scale), only then aligned - never a
            // subtraction across a far scale difference (1E-1073741760 against 1E+1073741760)
            int sl = left.Sign, sr = right.Sign;
            if (sl != sr) return sl < sr ? -1 : 1;
            if (sl == 0) return 0;
            int scl = left.Scale, scr = right.Scale;
            if (left._big is null && right._big is null && scl - (long)scr is >= -9 and <= 9)
                return sl * CompareCompactNear(in left, in right, scl - scr);
            long el = left.Precision - scl, er = right.Precision - scr;
            if (el != er) return el < er ? -sl : sl;
            return sl * CompareAligned(in left, in right);
        }

        // two compact magnitudes whose scales differ by d (|d| ≤ 9, stage 11d): the one with the
        // smaller scale times 10^|d| stays below 2^96·10^9 < 2^126, so the alignment fits 128 bits
        // and no digit counts are needed (2.50 against 2.5000)
        private static int CompareCompactNear(in FullDecimal a, in FullDecimal b, int d)
        {
            ulong ah = a._hi, al = a._lo, bh = b._hi, bl = b._lo;
            if (d < 0) Compact96.Mul128By64(ref ah, ref al, Compact96.Pow10[-d]);
            else if (d > 0) Compact96.Mul128By64(ref bh, ref bl, Compact96.Pow10[d]);
            return Compact96.CompareMagnitude(ah, al, bh, bl);
        }

        // |left| against |right|
        internal static int CompareMagnitudes(in FullDecimal left, in FullDecimal right)
        {
            bool zl = left.IsZero, zr = right.IsZero;
            if (zl || zr) return zl == zr ? 0 : zl ? -1 : 1;
            int scl = left.Scale, scr = right.Scale;
            if (left._big is null && right._big is null && scl - (long)scr is >= -9 and <= 9)
                return CompareCompactNear(in left, in right, scl - scr);
            long el = left.Precision - scl, er = right.Precision - scr;
            if (el != er) return el < er ? -1 : 1;
            return CompareAligned(in left, in right);
        }

        // magnitudes of equal adjusted exponents: the scale difference is at most the longer
        // mantissa's digit count, so the alignment is bounded by the operands
        private static int CompareAligned(in FullDecimal a, in FullDecimal b)
        {
            int sa = a.Scale, sb = b.Scale;
            if (a._big is null && b._big is null)
            {
                // < 10^29 after the alignment: fits 128 bits
                ulong ah = a._hi, al = a._lo, bh = b._hi, bl = b._lo;
                if (sa < sb) MulPow10In128(ref ah, ref al, sb - sa);
                else MulPow10In128(ref bh, ref bl, sa - sb);
                return Compact96.CompareMagnitude(ah, al, bh, bl);
            }
            FullInt ma = FullInt.Abs(a.MantissaRef()), mb = FullInt.Abs(b.MantissaRef());
            if (sa < sb) ma = FullInt.MultiplyByPow10(ma, sb - sa);
            else if (sb < sa) mb = FullInt.MultiplyByPow10(mb, sa - sb);
            return FullInt.Compare(ma, mb);
        }

        private static void MulPow10In128(ref ulong hi, ref ulong lo, int k)
        {
            while (k > 0)
            {
                int step = k > 19 ? 19 : k;
                Compact96.Mul128By64(ref hi, ref lo, Compact96.Pow10[step]);   // bounded by the caller
                k -= step;
            }
        }

        /// <summary>Compares by value: 1.5 and 1.50 are equal.</summary>
        public int CompareTo(FullDecimal other) => Compare(this, other);

        /// <summary>Compares by value; null is below every value; ArgumentException for another type.</summary>
        public int CompareTo(object? obj)
        {
            if (obj is null) return 1;
            if (obj is FullDecimal d) return Compare(this, d);
            throw new ArgumentException("The object is not a FullDecimal.", nameof(obj));
        }

        /// <summary>Equal by value: 1.5 equals 1.50; zeros of any scale are equal.</summary>
        public bool Equals(FullDecimal other)
        {
            if (_big is null && other._big is null && _ss == other._ss) return _lo == other._lo && _hi == other._hi;
            return Compare(this, other) == 0;
        }

        /// <summary>True only for a FullDecimal of the same value (design A9).</summary>
        public override bool Equals(object? obj) => obj is FullDecimal d && Equals(d);

        public static bool operator ==(FullDecimal left, FullDecimal right) => left.Equals(right);
        public static bool operator !=(FullDecimal left, FullDecimal right) => !left.Equals(right);

        // against a FullInt (a class): by value, a null FullInt equal to no FullDecimal, so `x == null`
        // is false instead of a conversion throwing ArgumentNullException (audit M4)
        public static bool operator ==(FullDecimal left, FullInt? right) => right is not null && Compare(left, FromMantissa(right, 0, copy: false)) == 0;
        public static bool operator !=(FullDecimal left, FullInt? right) => !(left == right);
        public static bool operator ==(FullInt? left, FullDecimal right) => right == left;
        public static bool operator !=(FullInt? left, FullDecimal right) => !(right == left);
        public static bool operator <(FullDecimal left, FullDecimal right) => Compare(left, right) < 0;
        public static bool operator >(FullDecimal left, FullDecimal right) => Compare(left, right) > 0;
        public static bool operator <=(FullDecimal left, FullDecimal right) => Compare(left, right) <= 0;
        public static bool operator >=(FullDecimal left, FullDecimal right) => Compare(left, right) >= 0;

        /// <summary>The larger value (left when equal).</summary>
        public static FullDecimal Max(FullDecimal left, FullDecimal right) => Compare(left, right) >= 0 ? left : right;

        /// <summary>The smaller value (left when equal).</summary>
        public static FullDecimal Min(FullDecimal left, FullDecimal right) => Compare(left, right) <= 0 ? left : right;

        // ---------------------------------------------------------------- the hash (§3.5)

        // hash = (m mod p) · (10⁻¹)^scale mod p, p = 2^61 − 1: equal values give equal hashes
        // whatever the scale and the form (m·10^k with scale s + k maps to the same residue).
        // Not promised stable across versions.
        private const ulong HashP = (1UL << 61) - 1;
        private const int HashTable = 64;
        // field initializers in this order (Inv10 first), no static constructor (beforefieldinit)
        private static readonly ulong Inv10 = PowMod(10, HashP - 2);
        private static readonly ulong[] InvPow10 = PowTable(Inv10), Pow10Mod = PowTable(10);

        private static ulong[] PowTable(ulong b)
        {
            var t = new ulong[HashTable];
            ulong x = 1;
            for (int i = 0; i < HashTable; i++)
            {
                t[i] = x;
                x = MulMod(x, b);
            }
            return t;
        }

        // a·b mod p for a, b < p: the product < 2^122; 2^61 ≡ 1
        private static ulong MulMod(ulong a, ulong b)
        {
            ulong hi = FullHelper.BigMul(a, b, out ulong lo);
            ulong r = (lo & HashP) + ((lo >> 61) | (hi << 3));
            r = (r & HashP) + (r >> 61);
            return r >= HashP ? r - HashP : r;
        }

        private static ulong PowMod(ulong b, ulong e)
        {
            ulong r = 1;
            while (e != 0)
            {
                if ((e & 1) != 0) r = MulMod(r, b);
                b = MulMod(b, b);
                e >>= 1;
            }
            return r;
        }

        public override int GetHashCode()
        {
            if (IsZero) return 0;
            ulong m;
            bool negative;
            if (_big is null)
            {
                // _hi·2^64 + _lo ≡ _hi·8 + (_lo >> 61) + (_lo & p)
                m = ((ulong)_hi << 3) + (_lo >> 61) + (_lo & HashP);
                m = (m & HashP) + (m >> 61);
                if (m >= HashP) m -= HashP;
                negative = (_ss & 1) != 0;
            }
            else
            {
                m = FullInt.DivRem(null, _big, HashP);   // |m| mod p, no allocation
                negative = _big.IsNegative;
            }
            if (negative && m != 0) m = HashP - m;
            int s = Scale;
            if (s != 0)
            {
                uint k = s > 0 ? (uint)s : (uint)-s;
                ulong f = k < HashTable ? (s > 0 ? InvPow10[k] : Pow10Mod[k]) : PowMod(s > 0 ? Inv10 : 10, k);
                m = MulMod(m, f);
            }
            return (int)m ^ (int)(m >> 32);
        }
    }
}
