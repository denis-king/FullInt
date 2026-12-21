using System;
using System.Collections.Generic;
using System.Globalization;

namespace FullNumerics.Prototype
{
    /// <summary>
    /// Stage 1a layout spike: value = mantissa x 10^-scale. Compact form (magnitude &lt; 2^64) in
    /// _low + a sign bit, otherwise a FullInt in _big. Invariants (design §2.2): _big != null is the
    /// discriminator; magnitude &lt; 2^64 is always compact; zero has no sign; trailing zeros kept;
    /// scale checked. Only + - x and the default-path division (19 digits, HalfEven, never rounded
    /// left of the point) are here: what the layout measurements need.
    /// </summary>
    public readonly struct ProtoDecimal : IEquatable<ProtoDecimal>
    {
        public const int DefaultDigits = 19;

        private readonly FullInt? _big;
        private readonly ulong _low;
        private readonly int _scale;
        private readonly int _flags;   // bit 0: sign of the compact form

        internal static readonly ulong[] Pow10 =
        {
            1UL, 10UL, 100UL, 1000UL, 10000UL, 100000UL, 1000000UL, 10000000UL, 100000000UL,
            1000000000UL, 10000000000UL, 100000000000UL, 1000000000000UL, 10000000000000UL,
            100000000000000UL, 1000000000000000UL, 10000000000000000UL, 100000000000000000UL,
            1000000000000000000UL, 10000000000000000000UL,
        };

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private ProtoDecimal(ulong low, bool negative, int scale)
        {
            _big = null;
            _low = low;
            _scale = scale;
            _flags = negative && low != 0 ? 1 : 0;
        }

        private ProtoDecimal(FullInt big, int scale)
        {
            _big = big;
            _low = 0;
            _scale = scale;
            _flags = 0;
        }

        // ---------------------------------------------------------------- construction

        public static ProtoDecimal FromParts(ulong magnitude, bool negative, int scale) => new ProtoDecimal(magnitude, negative, scale);

        /// <summary>A mantissa the caller owns: copied (design §2.3), then normalized.</summary>
        public static ProtoDecimal FromBig(FullInt mantissa, int scale) => Normalize(new FullInt(mantissa), scale);

        // takes ownership of m (a fresh result): compact when the magnitude fits a word
        private static ProtoDecimal Normalize(FullInt m, int scale)
        {
            if (m.IsNegative)
            {
                FullInt a = -m;
                if (a.GetBitLength() <= 64) return new ProtoDecimal((ulong)a, true, scale);
                return new ProtoDecimal(m, scale);
            }
            if (m.GetBitLength() <= 64) return new ProtoDecimal((ulong)m, false, scale);
            return new ProtoDecimal(m, scale);
        }

        public static ProtoDecimal FromDecimal(decimal d)
        {
            int[] bits = decimal.GetBits(d);
            ulong lo = (uint)bits[0] | ((ulong)(uint)bits[1] << 32);
            uint hi = (uint)bits[2];
            bool neg = bits[3] < 0;
            int scale = (bits[3] >> 16) & 0xFF;
            if (hi == 0) return new ProtoDecimal(lo, neg, scale);
            FullInt m = ((FullInt)(ulong)hi << 64) + (FullInt)lo;
            return new ProtoDecimal(neg ? -m : m, scale);
        }

        public static ProtoDecimal Parse(string s)
        {
            s = s.Trim();
            int scale = 0;
            int e = s.IndexOfAny(new[] { 'e', 'E' });
            if (e >= 0)
            {
                scale = -int.Parse(s.Substring(e + 1), CultureInfo.InvariantCulture);
                s = s.Substring(0, e);
            }
            int dot = s.IndexOf('.');
            if (dot >= 0)
            {
                scale = checked(scale + (s.Length - dot - 1));
                s = s.Remove(dot, 1);
            }
            return Normalize(FullInt.Parse(s, CultureInfo.InvariantCulture), scale);
        }

        // ---------------------------------------------------------------- accessors

        public bool IsCompact => _big is null;
        public int Scale => _scale;
        public bool IsNegative => _big is null ? (_flags & 1) != 0 : _big.IsNegative;
        public bool IsZero => _big is null && _low == 0;

        /// <summary>The signed mantissa as a new FullInt (a copy: never the stored one).</summary>
        public FullInt Mantissa => _big is null ? (IsNegative ? -(FullInt)_low : (FullInt)_low) : new FullInt(_big);

        // internal read: may return the stored object; callers never write into it
        private FullInt MantissaShared => _big ?? (IsNegative ? -(FullInt)_low : (FullInt)_low);

        public bool TryToDecimal(out decimal value)
        {
            value = 0;
            if (_scale < 0 || _scale > 28) return false;
            FullInt m = MantissaShared;
            FullInt a = m.IsNegative ? -m : m;
            if (a.GetBitLength() > 96) return false;
            ulong lo = (ulong)(a & ulong.MaxValue);
            uint hi = (uint)(ulong)(a >> 64);
            value = new decimal((int)(uint)lo, (int)(uint)(lo >> 32), (int)hi, m.IsNegative, (byte)_scale);
            return true;
        }

        public override string ToString()
        {
            FullInt m = MantissaShared;
            string digits = (m.IsNegative ? -m : m).ToString(CultureInfo.InvariantCulture);
            string sign = m.IsNegative ? "-" : "";
            if (_scale <= 0) return _scale == 0 ? sign + digits : sign + digits + "E+" + (-(long)_scale).ToString(CultureInfo.InvariantCulture);
            if (digits.Length <= _scale) digits = new string('0', _scale - digits.Length + 1) + digits;
            return sign + digits.Substring(0, digits.Length - _scale) + "." + digits.Substring(digits.Length - _scale);
        }

        // value and scale equal (the golden-file notion of "same result")
        public bool Equals(ProtoDecimal other) => _scale == other._scale && MantissaShared == other.MantissaShared;
        public override bool Equals(object? obj) => obj is ProtoDecimal d && Equals(d);
        public override int GetHashCode() => _scale ^ MantissaShared.GetHashCode();

        // ---------------------------------------------------------------- helpers

        private static int CheckScale(long s)
        {
            // design §2.2 invariant 6: int minus a margin (the margin itself is Q5; a provisional one here)
            if (s > int.MaxValue - 64 || s < int.MinValue + 64) throw new OverflowException("FullDecimal scale out of range");
            return (int)s;
        }

        internal static int Digits(ulong x)
        {
            // number of decimal digits; 0 for 0
            if (x == 0) return 0;
            int bits = 64 - FullHelper.LeadingZeroCount(x);
            int d = (bits * 1233) >> 12;            // floor(bits * log10 2), an estimate one low at most
            return x >= Pow10[d] ? d + 1 : d;       // Pow10[19] exists for d = 19
        }

        // FullInt.GetDecimalDigitCount gives 1 for 0; here 0 has no digits
        private static int Digits(FullInt x) => x.IsZero ? 0 : checked((int)x.GetDecimalDigitCount());

        // ---------------------------------------------------------------- + -

        public static ProtoDecimal operator -(ProtoDecimal a) =>
            a._big is null ? new ProtoDecimal(a._low, !a.IsNegative, a._scale) : new ProtoDecimal(-a._big, a._scale);

        public static ProtoDecimal operator -(ProtoDecimal a, ProtoDecimal b) => a + (-b);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public static ProtoDecimal operator +(ProtoDecimal a, ProtoDecimal b)
        {
            if (a._big is null && b._big is null)
            {
                ulong ma = a._low, mb = b._low;
                int s = a._scale;
                if (a._scale != b._scale)
                {
                    long diff = (long)b._scale - a._scale;
                    if (diff > 0)
                    {
                        if (ma != 0)
                        {
                            if (diff > 19) return AddBig(a, b);
                            if (FullHelper.BigMul(ma, Pow10[diff], out ma) != 0) return AddBig(a, b);
                        }
                        s = b._scale;
                    }
                    else if (mb != 0)
                    {
                        if (-diff > 19) return AddBig(a, b);
                        if (FullHelper.BigMul(mb, Pow10[-diff], out mb) != 0) return AddBig(a, b);
                    }
                }
                bool na = (a._flags & 1) != 0, nb = (b._flags & 1) != 0;
                if (na == nb)
                {
                    ulong sum = ma + mb;
                    if (sum < ma) return AddBig(a, b);
                    return new ProtoDecimal(sum, na, s);
                }
                return ma >= mb ? new ProtoDecimal(ma - mb, na, s) : new ProtoDecimal(mb - ma, nb, s);
            }
            return AddBig(a, b);
        }

        internal static ProtoDecimal AddBig(ProtoDecimal a, ProtoDecimal b)
        {
            FullInt ma = a.MantissaShared, mb = b.MantissaShared;
            int s = Math.Max(a._scale, b._scale);
            // a real implementation checks the resource rule here (design §3.4) before aligning
            if (a._scale < s) ma = FullInt.MultiplyByPow10(ma, s - a._scale);
            if (b._scale < s) mb = FullInt.MultiplyByPow10(mb, s - b._scale);
            return Normalize(ma + mb, s);
        }

        // ---------------------------------------------------------------- x

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public static ProtoDecimal operator *(ProtoDecimal a, ProtoDecimal b)
        {
            if (a._big is null && b._big is null)
            {
                int s = CheckScale((long)a._scale + b._scale);
                bool neg = ((a._flags ^ b._flags) & 1) != 0;
                ulong hi = FullHelper.BigMul(a._low, b._low, out ulong lo);
                if (hi == 0) return new ProtoDecimal(lo, neg, s);
                FullInt m = ((FullInt)hi << 64) + (FullInt)lo;
                return new ProtoDecimal(neg ? -m : m, s);
            }
            return MulBig(a, b);
        }

        internal static ProtoDecimal MulBig(ProtoDecimal a, ProtoDecimal b) =>
            Normalize(a.MantissaShared * b.MantissaShared, CheckScale((long)a._scale + b._scale));

        // ---------------------------------------------------------------- / (default path)

        /// <summary>
        /// Default path (design §3.2): working precision max(19, integer digits of the quotient),
        /// HalfEven, the ideal scale scale(a) - scale(b) raised only as needed; exact when it fits.
        /// </summary>
        public static ProtoDecimal operator /(ProtoDecimal a, ProtoDecimal b)
        {
            if (b.IsZero) throw new DivideByZeroException();
            long ideal = (long)a._scale - b._scale;
            if (a.IsZero) return new ProtoDecimal(0UL, false, CheckScale(ideal));
            if (a._big is null && b._big is null && TryDivCompact(a, b, ideal, out ProtoDecimal r)) return r;
            return DivBig(a, b);
        }

        private static bool TryDivCompact(ProtoDecimal a, ProtoDecimal b, long ideal, out ProtoDecimal result)
        {
            result = default;
            ulong mb = b._low;
            ulong c = a._low / mb, r = a._low - c * mb;
            long s = ideal;

            // extend: more digits while inexact and (fewer than 19 digits, or left of the point)
            while (r != 0)
            {
                long need = Math.Max(DefaultDigits - Digits(c), -s);
                if (need <= 0) break;
                int k = (int)Math.Min(need, 19);
                ulong hi = FullHelper.BigMul(r, Pow10[k], out ulong lo);      // r < mb: hi < mb
                ulong qk = FullHelper.Div128(hi, lo, mb, out r);
                if (FullHelper.BigMul(c, Pow10[k], out ulong clo) != 0) return false;
                ulong nc = clo + qk;
                if (nc < clo) return false;
                c = nc;
                s += k;
            }

            bool neg = ((a._flags ^ b._flags) & 1) != 0;
            int dc = Digits(c);
            long intDigits = Math.Max(0, dc - s);
            long target = Math.Max(DefaultDigits, intDigits);
            long cut = dc - target;

            if (cut > 0)
            {
                // too many digits at this scale (only when no extension happened): round off cut digits
                ulong p = Pow10[cut];
                ulong q = c / p, rem = c - q * p, half = p / 2;
                bool up = rem > half || (rem == half && (r != 0 || (q & 1) != 0));
                c = up ? q + 1 : q;
                s -= cut;
                if (Digits(c) > target && s > 0) { c /= 10; s--; }   // a carry to 10^target; never left of the point
            }
            else if (r != 0)
            {
                ulong other = mb - r;                                  // compare 2r with mb, no overflow
                bool up = r > other || (r == other && (c & 1) != 0);
                if (up)
                {
                    c++;
                    if (Digits(c) > target && s > 0) { c /= 10; s--; }   // a carry to 10^target; never left of the point
                }
            }
            else
            {
                // exact: give back the zeros the extension appended (the ideal-most scale)
                while (s > ideal && c % 10 == 0) { c /= 10; s--; }
            }

            result = new ProtoDecimal(c, neg, CheckScale(s));
            return true;
        }

        /// <summary>
        /// The explicit path (design §3.2): rounded to exactly <paramref name="digits"/> significant
        /// digits (also left of the point), HalfEven; exact results take the ideal-most scale.
        /// </summary>
        public static ProtoDecimal Divide(ProtoDecimal a, ProtoDecimal b, int digits)
        {
            if (digits < 1) throw new ArgumentOutOfRangeException(nameof(digits));
            if (b.IsZero) throw new DivideByZeroException();
            long ideal = (long)a._scale - b._scale;
            if (a.IsZero) return new ProtoDecimal(0UL, false, CheckScale(ideal));

            FullInt na = a.MantissaShared, nb = b.MantissaShared;
            bool neg = na.IsNegative != nb.IsNegative;
            FullInt n = na.IsNegative ? -na : na, d = nb.IsNegative ? -nb : nb;
            int dn = Digits(n), dd = Digits(d);

            // e: decimal shift so that the integer quotient n * 10^e / d has `digits` digits
            long e = (long)digits - (dn - dd) - 1;
            FullInt c, r;
            while (true)
            {
                c = e >= 0 ? FullInt.DivRem(FullInt.MultiplyByPow10(n, checked((int)e)), d, out r)
                           : FullInt.DivRem(n, FullInt.MultiplyByPow10(d, checked((int)-e)), out r);
                int dc = Digits(c);
                if (dc < digits && !r.IsZero) { e++; continue; }   // the estimate was one short
                if (dc > digits) { e--; continue; }
                break;
            }
            long s = ideal + e;
            if (r.IsZero)
            {
                // exact: as close to the ideal scale as `digits` allows - strip zeros above it,
                // pad zeros below it (1000 / 5 to 2 digits is 20e1, not 2e2; found by the vectors)
                while (s > ideal && !c.IsZero && (c % 10).IsZero) { c /= 10; s--; }
                while (s < ideal && Digits(c) < digits) { c *= 10; s++; }
            }
            else
            {
                FullInt div = e >= 0 ? d : FullInt.MultiplyByPow10(d, checked((int)-e));
                int cmp = (r + r).CompareTo(div);
                if (cmp > 0 || (cmp == 0 && !c.IsEven))
                {
                    c = c + 1;
                    if (Digits(c) > digits) { c /= 10; s--; }      // a carry to 10^digits
                }
            }
            return Normalize(neg ? -c : c, CheckScale(s));
        }

        internal static ProtoDecimal DivBig(ProtoDecimal a, ProtoDecimal b)
        {
            if (b.IsZero) throw new DivideByZeroException();
            long ideal = (long)a._scale - b._scale;
            if (a.IsZero) return new ProtoDecimal(0UL, false, CheckScale(ideal));

            FullInt na = a.MantissaShared, nb = b.MantissaShared;
            bool neg = na.IsNegative != nb.IsNegative;
            FullInt n = na.IsNegative ? -na : na, d = nb.IsNegative ? -nb : nb;

            long e = 0;
            FullInt c = FullInt.DivRem(n, d, out FullInt r);
            while (!r.IsZero)
            {
                long need = Math.Max(DefaultDigits - Digits(c), -(ideal + e));
                if (need <= 0) break;
                // a real implementation checks the resource rule here (design §3.4)
                e += need;
                c = FullInt.DivRem(FullInt.MultiplyByPow10(n, checked((int)e)), d, out r);
            }
            long s = ideal + e;

            int dc = Digits(c);
            long intDigits = Math.Max(0, dc - s);
            long target = Math.Max(DefaultDigits, intDigits);
            long cut = dc - target;

            if (cut > 0)
            {
                var (q, rem) = FullInt.DivRemByPow10(c, (int)cut);
                int cmp = (rem + rem).CompareTo(FullInt.MultiplyByPow10(1, (int)cut));
                bool up = cmp > 0 || (cmp == 0 && (!r.IsZero || !q.IsEven));
                c = up ? q + 1 : q;
                s -= cut;
                if (Digits(c) > target && s > 0) { c /= 10; s--; }   // a carry to 10^target; never left of the point
            }
            else if (!r.IsZero)
            {
                int cmp = (r + r).CompareTo(d);
                if (cmp > 0 || (cmp == 0 && !c.IsEven))
                {
                    c = c + 1;
                    if (Digits(c) > target && s > 0) { c /= 10; s--; }   // a carry to 10^target; never left of the point
                }
            }
            else
            {
                while (s > ideal && !c.IsZero && (c % 10).IsZero) { c /= 10; s--; }
            }

            return Normalize(neg ? -c : c, CheckScale(s));
        }
    }
}
