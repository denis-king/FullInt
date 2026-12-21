using System;
using System.Globalization;
using System.Numerics;

namespace FullNumerics.Prototype
{
    /// <summary>
    /// A naive reference of the design's rules on System.Numerics.BigInteger, written
    /// independently of ProtoDecimal (one digit at a time, no chunks, no compact path): a value is
    /// (mantissa, scale). Used only by the checks.
    /// </summary>
    internal static class Reference
    {
        public static (BigInteger M, int S) Add((BigInteger M, int S) a, (BigInteger M, int S) b)
        {
            int s = Math.Max(a.S, b.S);
            return (a.M * BigInteger.Pow(10, s - a.S) + b.M * BigInteger.Pow(10, s - b.S), s);
        }

        public static (BigInteger M, int S) Mul((BigInteger M, int S) a, (BigInteger M, int S) b) => (a.M * b.M, a.S + b.S);

        static int Digits(BigInteger x) => x.IsZero ? 0 : BigInteger.Abs(x).ToString(CultureInfo.InvariantCulture).Length;

        /// <summary>Default-path division: 19 digits or the integer digits (never left of the
        /// point), HalfEven, ideal scale raised only as needed, exact when it fits.</summary>
        public static (BigInteger M, int S) Div((BigInteger M, int S) a, (BigInteger M, int S) b)
        {
            const int P = 19;
            int ideal = a.S - b.S;
            if (a.M.IsZero) return (BigInteger.Zero, ideal);
            bool neg = a.M.Sign * b.M.Sign < 0;
            BigInteger n = BigInteger.Abs(a.M), d = BigInteger.Abs(b.M);

            // the exact quotient's digits at scale ideal + e, one more digit at a time
            int e = 0;
            BigInteger c = BigInteger.DivRem(n, d, out BigInteger r);
            while (!r.IsZero && (Digits(c) < P || ideal + e < 0))
            {
                e++;
                c = BigInteger.DivRem(n * BigInteger.Pow(10, e), d, out r);
            }
            int s = ideal + e;

            // working precision: max(P, integer digits)
            int dc = Digits(c);
            int target = Math.Max(P, Math.Max(0, dc - s));
            if (dc > target)
            {
                int cut = dc - target;
                BigInteger p = BigInteger.Pow(10, cut);
                BigInteger q = BigInteger.DivRem(c, p, out BigInteger rem);
                c = RoundHalfEven(q, rem * 2, p, !r.IsZero);
                s -= cut;
            }
            else if (!r.IsZero)
            {
                c = RoundHalfEven(c, r * 2, d, false);
            }
            if (Digits(c) > target && s > 0) { c /= 10; s--; }   // a carry to 10^target; never left of the point

            if (r.IsZero && dc <= target)
                while (s > ideal && !c.IsZero && (c % 10).IsZero) { c /= 10; s--; }

            return (neg ? -c : c, s);
        }

        static BigInteger RoundHalfEven(BigInteger q, BigInteger twiceRem, BigInteger unit, bool sticky)
        {
            int cmp = twiceRem.CompareTo(unit);
            if (cmp == 0 && sticky) cmp = 1;
            bool up = cmp > 0 || (cmp == 0 && !q.IsEven);
            return up ? q + 1 : q;
        }

        public static (BigInteger M, int S) Of(ProtoDecimal x) =>
            (BigInteger.Parse(x.Mantissa.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture), x.Scale);

        public static bool Same(ProtoDecimal x, (BigInteger M, int S) r) => Of(x).Equals(r);

        public static string Show((BigInteger M, int S) r) => $"{r.M.ToString(CultureInfo.InvariantCulture)}e-{r.S}";
    }
}
