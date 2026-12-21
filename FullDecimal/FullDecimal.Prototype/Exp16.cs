using System;
using System.Runtime.CompilerServices;

namespace FullNumerics.Prototype
{
    /// <summary>Experiment: Proto96's compact + and x in a 16-byte struct with no GC reference.</summary>
    public readonly struct Exp16
    {
        const ulong U32 = uint.MaxValue;
        private readonly ulong _lo;
        private readonly uint _hi;
        private readonly int _ss;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private Exp16(ulong hi, ulong lo, bool negative, int scale)
        {
            // straight-line (one block, no branch): the .NET 8 JIT then keeps the fields in registers
            _lo = lo; _hi = (uint)hi;
            _ss = (scale << 1) | ((negative & ((hi | lo) != 0)) ? 1 : 0);
        }

        public static Exp16 From(Proto96 p) => new Exp16(0, p.LoBits, p.Mantissa.IsNegative, p.Scale);
        internal ulong LoBits => _lo;

        [MethodImpl(MethodImplOptions.NoInlining)] static Exp16 Slow() => throw new OverflowException();
        [MethodImpl(MethodImplOptions.NoInlining)] static void ThrowSlow() => throw new OverflowException();

        // experiment: one return point
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Exp16 Mul1(Exp16 a, Exp16 b)
        {
            int s = (a._ss >> 1) + (b._ss >> 1);
            bool neg = ((a._ss ^ b._ss) & 1) != 0;
            ulong h = FullHelper.BigMul(a._lo, b._lo, out ulong l);
            if (((a._hi | b._hi) | (h >> 32)) != 0) ThrowSlow();
            return new Exp16(h, l, neg, s);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool Mul96By64(ref ulong hi, ref ulong lo, ulong m)
        {
            ulong h1 = FullHelper.BigMul(lo, m, out ulong l1);
            ulong h2 = FullHelper.BigMul(hi, m, out ulong l2);
            ulong t = h1 + l2;
            if (h2 != 0 || t < h1 || t > U32) return false;
            hi = t; lo = l1;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Exp16 operator +(Exp16 a, Exp16 b)
        {
            ulong ah = a._hi, al = a._lo, bh = b._hi, bl = b._lo;
            int sa = a._ss >> 1, sb = b._ss >> 1, s = sa;
            if (sa != sb)
            {
                long diff = (long)sb - sa;
                if (diff > 0)
                {
                    if (diff > 19) return Slow();
                    if ((ah | al) != 0 && !Mul96By64(ref ah, ref al, ProtoDecimal.Pow10[diff])) return Slow();
                    s = sb;
                }
                else
                {
                    if (diff < -19) return Slow();
                    if ((bh | bl) != 0 && !Mul96By64(ref bh, ref bl, ProtoDecimal.Pow10[-diff])) return Slow();
                }
            }
            bool na = (a._ss & 1) != 0, nb = (b._ss & 1) != 0;
            if (na == nb)
            {
                ulong lo = al + bl;
                ulong hi = ah + bh + (lo < al ? 1UL : 0UL);
                if (hi > U32) return Slow();
                return new Exp16(hi, lo, na, s);
            }
            if (ah > bh || (ah == bh && al >= bl))
                return new Exp16(ah - bh - (al < bl ? 1UL : 0UL), al - bl, na, s);
            return new Exp16(bh - ah - (bl < al ? 1UL : 0UL), bl - al, nb, s);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Exp16 operator *(Exp16 a, Exp16 b)
        {
            int s = (a._ss >> 1) + (b._ss >> 1);
            bool neg = ((a._ss ^ b._ss) & 1) != 0;
            if ((a._hi | b._hi) == 0)
            {
                ulong h = FullHelper.BigMul(a._lo, b._lo, out ulong l);
                if (h <= U32) return new Exp16(h, l, neg, s);
            }
            return Slow();
        }
    }
}
