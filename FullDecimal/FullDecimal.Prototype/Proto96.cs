using System;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace FullNumerics.Prototype
{
    /// <summary>
    /// Variant B of the layout spike: the same 24 bytes as ProtoDecimal, but the compact mantissa is
    /// 96 bits (_lo 64 + _hi 32, as decimal's), the sign packed into the scale word
    /// (_ss = scale &lt;&lt; 1 | sign; scale range ±(2^30 − 64)). Canonical: magnitude &lt; 2^96 ⇒
    /// compact. Own arithmetic, no System.Decimal inside. The big path reuses ProtoDecimal's.
    /// </summary>
    public readonly struct Proto96 : IEquatable<Proto96>
    {
        public const int DefaultDigits = 19;
        const int MaxScale = (1 << 30) - 64;
        const ulong U32 = uint.MaxValue;

        private readonly FullInt? _big;
        private readonly ulong _lo;
        private readonly uint _hi;
        private readonly int _ss;      // scale << 1 | sign (sign of the compact form)

        static readonly ulong[] Pow10 = ProtoDecimal.Pow10;
        static readonly ulong[] P10Hi = new ulong[30], P10Lo = new ulong[30];   // 10^0 .. 10^29 as 128-bit

        static Proto96()
        {
            for (int i = 0; i < 30; i++)
            {
                BigInteger p = BigInteger.Pow(10, i);
                P10Lo[i] = (ulong)(p & ulong.MaxValue);
                P10Hi[i] = (ulong)(p >> 64);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private Proto96(ulong hi, ulong lo, bool negative, int scale)
        {
            // straight-line (one block, no branch): the .NET 8 JIT then keeps the fields in registers
            _big = null;
            _lo = lo;
            _hi = (uint)hi;
            _ss = (scale << 1) | ((negative & ((hi | lo) != 0)) ? 1 : 0);
        }

        // raw fields, straight-line: the single exit of + and x (see there)
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private Proto96(FullInt? big, ulong lo, uint hi, int ss)
        {
            _big = big;
            _lo = lo;
            _hi = hi;
            _ss = ss;
        }

        private Proto96(FullInt big, int scale)
        {
            _big = big;
            _lo = 0;
            _hi = 0;
            _ss = scale << 1;
        }

        // ---------------------------------------------------------------- accessors, conversions

        public int Scale => _ss >> 1;
        internal ulong LoBits => _lo;
        internal bool SignBitOnZero => _big is null && (_lo | _hi) == 0 && (_ss & 1) != 0;   // invariant: never
        public bool IsCompact => _big is null;
        public bool IsZero => _big is null && (_lo | _hi) == 0;
        bool Neg => _big is null ? (_ss & 1) != 0 : _big.IsNegative;

        public FullInt Mantissa
        {
            get
            {
                if (_big is not null) return new FullInt(_big);
                FullInt m = _hi == 0 ? (FullInt)_lo : ((FullInt)(ulong)_hi << 64) + (FullInt)_lo;
                return Neg ? -m : m;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int CheckScale(long s)
        {
            if (s > MaxScale || s < -MaxScale) ThrowScale();
            return (int)s;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ThrowScale() => throw new OverflowException("FullDecimal scale out of range");

        /// <summary>A mantissa (copied) and a scale, normalized: compact when the magnitude &lt; 2^96.</summary>
        public static Proto96 FromBig(FullInt mantissa, int scale)
        {
            CheckScale(scale);
            bool neg = mantissa.IsNegative;
            FullInt a = neg ? -mantissa : mantissa;
            if (a.GetBitLength() <= 96)
            {
                ulong lo = (ulong)(a & ulong.MaxValue);
                ulong hi = (ulong)(a >> 64);
                return new Proto96(hi, lo, neg, scale);
            }
            return new Proto96(new FullInt(mantissa), scale);
        }

        public static Proto96 FromProto(ProtoDecimal p) => FromBig(p.Mantissa, p.Scale);
        public ProtoDecimal ToProto() => ProtoDecimal.FromBig(Mantissa, Scale);
        public static Proto96 FromDecimal(decimal d) => FromProto(ProtoDecimal.FromDecimal(d));

        public override string ToString() => ToProto().ToString();
        public bool Equals(Proto96 other) => Scale == other.Scale && Mantissa == other.Mantissa;
        public override bool Equals(object? obj) => obj is Proto96 p && Equals(p);
        public override int GetHashCode() => Scale ^ Mantissa.GetHashCode();

        // ---------------------------------------------------------------- 96-bit helpers (hi < 2^32)

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool Mul96By64(ref ulong hi, ref ulong lo, ulong m)
        {
            ulong h1 = FullHelper.BigMul(lo, m, out ulong l1);
            ulong h2 = FullHelper.BigMul(hi, m, out ulong l2);
            ulong t = h1 + l2;
            if (h2 != 0 || t < h1 || t > U32) return false;
            hi = t;
            lo = l1;
            return true;
        }

        static bool Scale96(ref ulong hi, ref ulong lo, long k)
        {
            while (k > 0)
            {
                int step = (int)Math.Min(k, 19);
                if (!Mul96By64(ref hi, ref lo, Pow10[step])) return false;
                k -= step;
            }
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ulong Div96By64(ref ulong hi, ref ulong lo, ulong d)
        {
            ulong q1 = hi / d, r1 = hi - q1 * d;
            ulong q0 = FullHelper.Div128(r1, lo, d, out ulong r);
            hi = q1;
            lo = q0;
            return r;
        }

        static int Digits96(ulong hi, ulong lo)
        {
            if (hi == 0) return ProtoDecimal.Digits(lo);
            int bits = 128 - FullHelper.LeadingZeroCount(hi);
            int d = (bits * 1233) >> 12;
            bool ge = hi > P10Hi[d] || (hi == P10Hi[d] && lo >= P10Lo[d]);
            return ge ? d + 1 : d;
        }

        // ---------------------------------------------------------------- + -

        public static Proto96 operator -(Proto96 a) =>
            a._big is null ? new Proto96(a._hi, a._lo, !a.Neg, a.Scale) : new Proto96(-a._big, a.Scale);

        public static Proto96 operator -(Proto96 a, Proto96 b) => a + (-b);

        // One return point, in + and x alike: with several, the .NET 8 JIT merges the struct results
        // of the inlined operator through a temporary in memory (a 16-byte reload of fields just
        // stored apart: a store-forwarding stall, ~2x the cost). The slow path is deconstructed
        // into the same fields. .NET 10 needs none of this.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Proto96 operator +(Proto96 a, Proto96 b)
        {
            ulong lo = 0, hi = 0;
            int ss = 0;
            int path = 2;                                   // 0: done, 1: far alignment, 2: big
            if (a._big is null && b._big is null)
            {
                ulong ah = a._hi, al = a._lo, bh = b._hi, bl = b._lo;
                int sa = a._ss >> 1, sb = b._ss >> 1, s = sa;
                bool fits = true;
                if (sa != sb)
                {
                    // up to 19 digits: one multiply, inlined; more: out of line
                    long diff = (long)sb - sa;
                    if (diff > 0)
                    {
                        if (diff > 19) { fits = false; path = 1; }
                        else if ((ah | al) != 0) fits = Mul96By64(ref ah, ref al, Pow10[diff]);
                        s = sb;
                    }
                    else if (diff < -19) { fits = false; path = 1; }
                    else if ((bh | bl) != 0) fits = Mul96By64(ref bh, ref bl, Pow10[-diff]);
                }
                if (fits)
                {
                    int na = a._ss & 1, nb = b._ss & 1, neg;
                    if (na == nb)
                    {
                        lo = al + bl;
                        hi = ah + bh + (lo < al ? 1UL : 0UL);
                        neg = na;
                        if (hi <= U32) path = 0;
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
                Proto96 r = path == 1 ? AddFar(in a, in b) : Big(in a, in b, '+');
                big = r._big; lo = r._lo; hi = r._hi; ss = r._ss;
            }
            return new Proto96(big, lo, (uint)hi, ss);
        }

        // alignment by more than 19 digits: still compact when it fits 96 bits
        [MethodImpl(MethodImplOptions.NoInlining)]
        static Proto96 AddFar(in Proto96 a, in Proto96 b)
        {
            ulong ah = a._hi, al = a._lo, bh = b._hi, bl = b._lo;
            int sa = a.Scale, sb = b.Scale;
            if (sb > sa) { if ((ah | al) != 0 && !Scale96(ref ah, ref al, (long)sb - sa)) return Big(in a, in b, '+'); }
            else if ((bh | bl) != 0 && !Scale96(ref bh, ref bl, (long)sa - sb)) return Big(in a, in b, '+');
            var x = new Proto96(ah, al, a.Neg, Math.Max(sa, sb));
            var y = new Proto96(bh, bl, b.Neg, Math.Max(sa, sb));
            return x + y;                                   // same scale now
        }

        // experiment: the same operators as standalone calls (decimal's shape)
        [MethodImpl(MethodImplOptions.NoInlining)] public static Proto96 AddNI(Proto96 a, Proto96 b) => a + b;
        [MethodImpl(MethodImplOptions.NoInlining)] public static Proto96 MulNI(Proto96 a, Proto96 b) => a * b;

        // ---------------------------------------------------------------- x

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Proto96 operator *(Proto96 a, Proto96 b)
        {
            ulong lo = 0, hi = 0;
            int ss = 0;
            bool done = false;
            if (a._big is null && b._big is null)
            {
                int s = CheckScale((long)(a._ss >> 1) + (b._ss >> 1));
                if ((a._hi | b._hi) == 0)
                {
                    hi = FullHelper.BigMul(a._lo, b._lo, out lo);
                    done = hi <= U32;
                }
                else if (a._hi == 0 || b._hi == 0)
                {
                    hi = a._hi | (ulong)b._hi;
                    lo = a._hi != 0 ? a._lo : b._lo;
                    done = Mul96By64(ref hi, ref lo, a._hi != 0 ? b._lo : a._lo);
                }
                ss = (s << 1) | ((a._ss ^ b._ss) & 1 & ((hi | lo) != 0 ? 1 : 0));
            }
            FullInt? big = null;
            if (!done)
            {
                Proto96 r = Big(in a, in b, '*');
                big = r._big; lo = r._lo; hi = r._hi; ss = r._ss;
            }
            return new Proto96(big, lo, (uint)hi, ss);
        }

        // ---------------------------------------------------------------- / (default path)

        public static Proto96 operator /(Proto96 a, Proto96 b)
        {
            if (b.IsZero) throw new DivideByZeroException();
            long ideal = (long)a.Scale - b.Scale;
            if (a.IsZero) return new Proto96(0, 0, false, CheckScale(ideal));
            if (a._big is null && b._big is null && b._hi == 0)
            {
                bool neg = ((a._ss ^ b._ss) & 1) != 0;
                // both in one word (the common case): all in 64 bits; the 96-bit path when it overflows
                if (a._hi == 0 && TryDivCompact64(a._lo, b._lo, ideal, neg, out Proto96 r)) return r;
                if (TryDivCompact(a, b._lo, ideal, neg, out r)) return r;
            }
            return Big(in a, in b, '/');
        }

        // ProtoDecimal's one-word division: the quotient c grows to at most 19 digits (< 2^64) on the
        // default path unless it has more integer digits, which then come from a 64-bit dividend anyway
        static bool TryDivCompact64(ulong n, ulong d, long ideal, bool neg, out Proto96 result)
        {
            result = default;
            ulong c = n / d, r = n - c * d;
            long s = ideal;

            while (r != 0)
            {
                long need = Math.Max(DefaultDigits - ProtoDecimal.Digits(c), -s);
                if (need <= 0) break;
                int k = (int)Math.Min(need, 19);
                ulong hi = FullHelper.BigMul(r, Pow10[k], out ulong lo);      // r < d: hi < d
                ulong qk = FullHelper.Div128(hi, lo, d, out r);
                if (FullHelper.BigMul(c, Pow10[k], out ulong clo) != 0) return false;
                ulong nc = clo + qk;
                if (nc < clo) return false;
                c = nc;
                s += k;
            }

            int dc = ProtoDecimal.Digits(c);
            long target = Math.Max(DefaultDigits, Math.Max(0, dc - s));
            long cut = dc - target;

            if (cut > 0)
            {
                ulong p = Pow10[cut];
                ulong q = c / p, rem = c - q * p, half = p / 2;
                bool up = rem > half || (rem == half && (r != 0 || (q & 1) != 0));
                c = up ? q + 1 : q;
                s -= cut;
                if (ProtoDecimal.Digits(c) > target && s > 0) { c /= 10; s--; }
            }
            else if (r != 0)
            {
                ulong other = d - r;
                bool up = r > other || (r == other && (c & 1) != 0);
                if (up)
                {
                    c++;
                    if (c == 0) return false;                                   // 2^64: the 96-bit path
                    if (ProtoDecimal.Digits(c) > target && s > 0) { c /= 10; s--; }
                }
            }
            else
            {
                while (s > ideal && c % 10 == 0) { c /= 10; s--; }
            }

            result = new Proto96(0, c, neg, CheckScale(s));
            return true;
        }

        static bool TryDivCompact(Proto96 a, ulong d, long ideal, bool neg, out Proto96 result)
        {
            result = default;
            ulong ch = a._hi, cl = a._lo;
            ulong r = Div96By64(ref ch, ref cl, d);
            long s = ideal;

            while (r != 0)
            {
                long need = Math.Max(DefaultDigits - Digits96(ch, cl), -s);
                if (need <= 0) break;
                int k = (int)Math.Min(need, 19);
                ulong h2 = FullHelper.BigMul(r, Pow10[k], out ulong l2);   // r < d: h2 < d
                ulong qk = FullHelper.Div128(h2, l2, d, out r);
                if (!Mul96By64(ref ch, ref cl, Pow10[k])) return false;
                ulong nl = cl + qk;
                ulong nh = ch + (nl < cl ? 1UL : 0UL);
                if (nh > U32) return false;
                ch = nh;
                cl = nl;
                s += k;
            }

            int dc = Digits96(ch, cl);
            long target = Math.Max(DefaultDigits, Math.Max(0, dc - s));
            long cut = dc - target;

            if (cut > 0)
            {
                if (cut > 19) return false;
                ulong p = Pow10[cut], half = p / 2;
                ulong rem = Div96By64(ref ch, ref cl, p);
                bool up = rem > half || (rem == half && (r != 0 || (cl & 1) != 0));
                s -= cut;
                if (up && !Inc(ref ch, ref cl, ref s, target)) return false;
            }
            else if (r != 0)
            {
                ulong other = d - r;
                bool up = r > other || (r == other && (cl & 1) != 0);
                if (up && !Inc(ref ch, ref cl, ref s, target)) return false;
            }
            else
            {
                while (s > ideal)
                {
                    ulong th = ch, tl = cl;
                    if (Div96By64(ref th, ref tl, 10) != 0) break;
                    ch = th; cl = tl; s--;
                }
            }

            result = new Proto96(ch, cl, neg, CheckScale(s));
            return true;
        }

        // c + 1, then a carry to 10^target dropped back to target digits (never left of the point)
        static bool Inc(ref ulong ch, ref ulong cl, ref long s, long target)
        {
            cl++;
            if (cl == 0) ch++;
            if (ch > U32) return false;
            if (Digits96(ch, cl) > target && s > 0) { Div96By64(ref ch, ref cl, 10); s--; }
            return true;
        }

        // ---------------------------------------------------------------- the big path (via ProtoDecimal's)

        [MethodImpl(MethodImplOptions.NoInlining)]     // the cold path stays out of the hot loops
        internal static Proto96 Big(in Proto96 a, in Proto96 b, char op)
        {
            ProtoDecimal pa = a.ToProto(), pb = b.ToProto();
            ProtoDecimal r = op switch
            {
                '+' => ProtoDecimal.AddBig(pa, pb),
                '*' => ProtoDecimal.MulBig(pa, pb),
                _ => ProtoDecimal.DivBig(pa, pb),
            };
            return FromProto(r);
        }
    }

    /// <summary>
    /// Variant A of the layout spike: the compact form is a System.Decimal (96-bit mantissa, scale
    /// 0..28); + and x delegated to it with an exactness check (decimal rounds silently when a
    /// result needs more than 96 bits: the result's scale then drops). 32 bytes. Division is not
    /// here: decimal's division has other rules, so it would need variant B's own code anyway.
    /// </summary>
    public readonly struct ProtoDec
    {
        private readonly decimal _small;
        private readonly FullInt? _big;
        private readonly int _scale;     // the big form's scale

        private ProtoDec(decimal small) { _small = small; _big = null; _scale = 0; }
        private ProtoDec(FullInt big, int scale) { _small = 0; _big = big; _scale = scale; }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe int ScaleOf(decimal d) => (*(int*)&d >> 16) & 0xFF;   // flags first on .NET Framework and .NET

        public bool IsCompact => _big is null;
        public int Scale => _big is null ? ScaleOf(_small) : _scale;
        public FullInt Mantissa => _big is null ? ProtoDecimal.FromDecimal(_small).Mantissa : new FullInt(_big);

        public static ProtoDec FromDecimal(decimal d) => new ProtoDec(d == 0 ? new decimal(0, 0, 0, false, (byte)ScaleOf(d)) : d);

        public static ProtoDec FromProto(ProtoDecimal p) =>
            p.TryToDecimal(out decimal d) ? FromDecimal(d) : new ProtoDec(p.Mantissa, p.Scale);

        public ProtoDecimal ToProto() => _big is null ? ProtoDecimal.FromDecimal(_small) : ProtoDecimal.FromBig(_big, _scale);

        public static ProtoDec operator +(ProtoDec a, ProtoDec b)
        {
            if (a._big is null && b._big is null)
            {
                int s = Math.Max(ScaleOf(a._small), ScaleOf(b._small));
                try
                {
                    decimal r = a._small + b._small;
                    if (ScaleOf(r) == s) return r == 0 ? new ProtoDec(new decimal(0, 0, 0, false, (byte)s)) : new ProtoDec(r);
                }
                catch (OverflowException) { }
            }
            return FromProto(ProtoDecimal.AddBig(a.ToProto(), b.ToProto()));
        }

        public static ProtoDec operator *(ProtoDec a, ProtoDec b)
        {
            if (a._big is null && b._big is null)
            {
                int s = ScaleOf(a._small) + ScaleOf(b._small);
                if (s <= 28)
                {
                    try
                    {
                        decimal r = a._small * b._small;
                        if (r == 0) return new ProtoDec(new decimal(0, 0, 0, false, (byte)s));
                        if (ScaleOf(r) == s) return new ProtoDec(r);
                    }
                    catch (OverflowException) { }
                }
            }
            return FromProto(ProtoDecimal.MulBig(a.ToProto(), b.ToProto()));
        }
    }
}
