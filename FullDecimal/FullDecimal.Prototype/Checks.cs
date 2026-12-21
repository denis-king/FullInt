using System;
using System.Globalization;
using System.Numerics;

namespace FullNumerics.Prototype
{
    /// <summary>Correctness of the prototype: against decimal (exact + and x within its range),
    /// against the BigInteger reference (+ x / everywhere), and compact path against big path.</summary>
    internal static class Checks
    {
        static int _failures, _checks;

        public static int Run(int count)
        {
            var rnd = new Random(20261221);
            Samples();

            for (int i = 0; i < count; i++)
            {
                // against decimal: + with up to 19 digits, x with up to 14 (the product stays within 28)
                Decimal(Gen(rnd, 19, 0, 10), Gen(rnd, 19, 0, 10), '+');
                Decimal(Gen(rnd, 14, 0, 14), Gen(rnd, 14, 0, 14), '*');

                // against the reference, compact and big inputs, negative scales too
                ProtoDecimal a = Gen(rnd, rnd.Next(4) == 0 ? 40 : 20, -5, 25);
                ProtoDecimal b = Gen(rnd, rnd.Next(4) == 0 ? 40 : 20, -5, 25);
                Ref(a, b, '+');
                Ref(a, b, '*');
                if (!b.IsZero) Ref(a, b, '/');

                // small divisors and dividends (the common money shapes)
                ProtoDecimal sa = Gen(rnd, 8, 0, 4), sb = Gen(rnd, 4, 0, 2);
                if (!sb.IsZero) Ref(sa, sb, '/');

                // the layout variants B (Proto96) and A (ProtoDec) on the same operands
                Variants(a, b);
                Variants(sa, sb);
                Variants(Gen(rnd, 28, 0, 20), Gen(rnd, 28, 0, 20));
                // zero results from negative operands: x + (-x), x * 0 (the sign bit must not stay)
                Variants(a, -a);
                Variants(-a, ProtoDecimal.FromParts(0, false, rnd.Next(0, 5)));
            }

            Console.WriteLine($"checks: {_checks}, failures: {_failures}");
            return _failures == 0 ? 0 : 1;
        }

        static void Samples()
        {
            string[,] cases =
            {
                { "1", "3", "0.3333333333333333333" },
                { "2", "3", "0.6666666666666666667" },
                { "10", "4", "2.5" },
                { "1.00", "1", "1.00" },
                { "6.0", "2", "3.0" },
                { "2.0", "1.0", "2" },
                { "1", "4", "0.25" },
                { "12345678901234567890123", "1", "12345678901234567890123" },
                { "12345678901234567890123", "1.0", "12345678901234567890123" },
                { "100", "3", "33.33333333333333333" },
                { "1E+30", "3", "333333333333333333333333333333" },
                { "1", "30", "0.03333333333333333333" },
                { "9999999999999999999.5", "1", "10000000000000000000" },
                { "0.00", "1", "0.00" },
            };
            for (int i = 0; i < cases.GetLength(0); i++)
            {
                ProtoDecimal q = ProtoDecimal.Parse(cases[i, 0]) / ProtoDecimal.Parse(cases[i, 1]);
                _checks++;
                string got = q.ToString();
                if (got != cases[i, 2])
                {
                    _failures++;
                    Console.WriteLine($"sample {cases[i, 0]} / {cases[i, 1]}: got {got}, expected {cases[i, 2]}");
                }
                Ref(ProtoDecimal.Parse(cases[i, 0]), ProtoDecimal.Parse(cases[i, 1]), '/');
                Variants(ProtoDecimal.Parse(cases[i, 0]), ProtoDecimal.Parse(cases[i, 1]));
                Variants(-ProtoDecimal.Parse(cases[i, 0]), ProtoDecimal.Parse(cases[i, 1]));
            }
        }

        static void Variants(ProtoDecimal a, ProtoDecimal b)
        {
            Proto96 x = Proto96.FromProto(a), y = Proto96.FromProto(b);
            V96(a, b, '+', x + y, Reference.Add(Reference.Of(a), Reference.Of(b)));
            V96(a, b, '*', x * y, Reference.Mul(Reference.Of(a), Reference.Of(b)));
            if (!b.IsZero) V96(a, b, '/', x / y, Reference.Div(Reference.Of(a), Reference.Of(b)));
            if (a.Scale >= 0 && a.Scale <= 28 && b.Scale >= 0 && b.Scale <= 28)
            {
                ProtoDec p = ProtoDec.FromProto(a), q = ProtoDec.FromProto(b);
                VDec(a, b, '+', p + q, Reference.Add(Reference.Of(a), Reference.Of(b)));
                VDec(a, b, '*', p * q, Reference.Mul(Reference.Of(a), Reference.Of(b)));
            }
        }

        static void V96(ProtoDecimal a, ProtoDecimal b, char op, Proto96 got, (BigInteger M, int S) expected)
        {
            _checks++;
            var g = Reference.Of(got.ToProto());
            bool canonical = got.IsCompact == (BigInteger.Abs(g.M) < BigInteger.One << 96) && !got.SignBitOnZero;
            if (!g.Equals(expected) || !canonical)
            {
                _failures++;
                if (_failures < 20) Console.WriteLine($"Proto96 {a} {op} {b}: got {got} (compact {got.IsCompact}), expected {Reference.Show(expected)}");
            }
        }

        static void VDec(ProtoDecimal a, ProtoDecimal b, char op, ProtoDec got, (BigInteger M, int S) expected)
        {
            _checks++;
            if (!Reference.Of(got.ToProto()).Equals(expected))
            {
                _failures++;
                if (_failures < 20) Console.WriteLine($"ProtoDec {a} {op} {b}: got {got.ToProto()}, expected {Reference.Show(expected)}");
            }
        }

        internal static ProtoDecimal Gen(Random rnd, int maxDigits, int minScale, int maxScale)
        {
            int kind = rnd.Next(20);
            int scale = rnd.Next(minScale, maxScale + 1);
            if (kind == 0) return ProtoDecimal.FromParts(0, false, scale);
            if (kind == 1 && maxDigits >= 20) return ProtoDecimal.FromParts(ulong.MaxValue - (ulong)rnd.Next(3), rnd.Next(2) == 0, scale);
            if (kind == 2) return ProtoDecimal.FromParts(ProtoDecimal.Pow10[rnd.Next(Math.Min(20, maxDigits))], rnd.Next(2) == 0, scale);
            int digits = rnd.Next(1, maxDigits + 1);
            var sb = new System.Text.StringBuilder();
            if (rnd.Next(2) == 0) sb.Append('-');
            sb.Append((char)('1' + rnd.Next(9)));
            for (int i = 1; i < digits; i++) sb.Append((char)('0' + rnd.Next(10)));
            if (rnd.Next(5) == 0) for (int i = rnd.Next(1, 4); i > 0; i--) sb.Append('0');   // trailing zeros
            return ProtoDecimal.FromBig(FullInt.Parse(sb.ToString(), CultureInfo.InvariantCulture), scale);
        }

        static void Decimal(ProtoDecimal a, ProtoDecimal b, char op)
        {
            if (!a.TryToDecimal(out decimal da) || !b.TryToDecimal(out decimal db)) return;
            decimal dr;
            ProtoDecimal pr;
            if (op == '+') { dr = da + db; pr = a + b; }
            else { dr = da * db; pr = a * b; }
            _checks++;
            int[] bits = decimal.GetBits(dr);
            // decimal drops the scale of a zero product (0.00 * 1.5 = 0): a known difference, not checked
            if (op == '*' && dr == 0) return;
            // results over decimal's 96 bits / 28 digits: decimal rounds them, nothing to compare
            if (!pr.TryToDecimal(out _) || pr.Mantissa.ToString().TrimStart('-').Length > 28) return;
            bool ok = pr.TryToDecimal(out decimal pd) && pd == dr && ((bits[3] >> 16) & 0xFF) == pr.Scale;
            if (!ok)
            {
                _failures++;
                if (_failures < 20) Console.WriteLine($"decimal {a} {op} {b}: got {pr}, decimal {dr.ToString(CultureInfo.InvariantCulture)}");
            }
        }

        static void Ref(ProtoDecimal a, ProtoDecimal b, char op)
        {
            var ra = Reference.Of(a);
            var rb = Reference.Of(b);
            (BigInteger M, int S) expected;
            ProtoDecimal got, big;
            switch (op)
            {
                case '+': expected = Reference.Add(ra, rb); got = a + b; big = ProtoDecimal.AddBig(a, b); break;
                case '*': expected = Reference.Mul(ra, rb); got = a * b; big = ProtoDecimal.MulBig(a, b); break;
                default: expected = Reference.Div(ra, rb); got = a / b; big = ProtoDecimal.DivBig(a, b); break;
            }
            _checks++;
            bool canonical = got.IsCompact == (BigInteger.Abs(Reference.Of(got).M) <= ulong.MaxValue)
                          && big.IsCompact == got.IsCompact;
            if (!Reference.Same(got, expected) || !Reference.Same(big, expected) || !canonical)
            {
                _failures++;
                if (_failures < 20)
                    Console.WriteLine($"ref {a} {op} {b}: got {got} (compact {got.IsCompact}), big path {big}, expected {Reference.Show(expected)}");
            }
        }
    }
}

#if NET
namespace FullNumerics.Prototype
{
    /// <summary>Random differential checks against libmpdec at any size (net8.0 only).</summary>
    internal static class MpdecChecks
    {
        public static int Run(int count)
        {
            var rnd = new Random(1221);
            IntPtr exact = LibMpdec.NewContext(LibMpdec.MaxPrec);
            IntPtr ctx = LibMpdec.NewContext(19);
            int checks = 0, failures = 0;

            void Compare(string what, ProtoDecimal a, ProtoDecimal b, ProtoDecimal got, IntPtr res)
            {
                checks++;
                ProtoDecimal exp = LibMpdec.ToProto(res);
                if (!got.Equals(exp))
                {
                    failures++;
                    if (failures <= 10) Console.WriteLine($"mpdec {what}: {a} | {b}\n  got      {got}\n  libmpdec {exp}");
                }
            }

            for (int i = 0; i < count; i++)
            {
                int maxDigits = rnd.Next(3) switch { 0 => 20, 1 => 200, _ => 2000 };
                ProtoDecimal a = Gen(rnd, maxDigits), b = Gen(rnd, maxDigits);
                IntPtr pa = LibMpdec.New(a.Mantissa, a.Scale, exact), pb = LibMpdec.New(b.Mantissa, b.Scale, exact);
                IntPtr r = LibMpdec.mpd_qnew();
                try
                {
                    LibMpdec.mpd_qadd(r, pa, pb, exact, out _);
                    Compare("+", a, b, a + b, r);
                    LibMpdec.mpd_qmul(r, pa, pb, exact, out _);
                    Compare("*", a, b, a * b, r);
                    if (b.IsZero) continue;

                    // default path: prec = max(19, integer digits of the quotient); an inexact
                    // result with a positive exponent is a carry to 10^k: the quotient rounded to an
                    // integer, re-expressed at exponent 0 (A1). (A redo with one digit more was wrong
                    // when that redo is inexact too: found by the stage 2 generator.)
                    LibMpdec.mpd_qdivint(r, pa, pb, exact, out _);
                    string iq = LibMpdec.ToSci(r).TrimStart('-');
                    long intDigits = iq == "0" ? 0 : iq.Length;
                    long prec = Math.Max(19, intDigits);
                    LibMpdec.SetPrec(ctx, prec);
                    uint st = 0;
                    LibMpdec.mpd_qdiv_st(r, pa, pb, ctx, ref st);
                    if ((st & LibMpdec.Inexact) != 0 && LibMpdec.ToProto(r).Scale < 0)
                        LibMpdec.mpd_qrescale(r, r, 0, exact, out _);
                    Compare("/", a, b, a / b, r);

                    // explicit path: exactly `digits`
                    int digits = rnd.Next(1, 300);
                    LibMpdec.SetPrec(ctx, digits);
                    LibMpdec.mpd_qdiv(r, pa, pb, ctx, out _);
                    Compare($"Divide({digits})", a, b, ProtoDecimal.Divide(a, b, digits), r);
                }
                finally
                {
                    LibMpdec.mpd_del(pa); LibMpdec.mpd_del(pb); LibMpdec.mpd_del(r);
                }
            }
            Console.WriteLine($"libmpdec checks: {checks}, failures: {failures}");
            return failures == 0 ? 0 : 1;
        }

        static ProtoDecimal Gen(Random rnd, int maxDigits)
        {
            int scale = rnd.Next(-30, maxDigits + 30);
            if (rnd.Next(25) == 0) return ProtoDecimal.FromParts(0, false, scale);
            int digits = rnd.Next(1, maxDigits + 1);
            var sb = new System.Text.StringBuilder();
            if (rnd.Next(2) == 0) sb.Append('-');
            sb.Append((char)('1' + rnd.Next(9)));
            for (int i = 1; i < digits; i++) sb.Append(rnd.Next(8) == 0 ? '9' : (char)('0' + rnd.Next(10)));
            if (rnd.Next(5) == 0) sb.Append('0', rnd.Next(1, 30));
            return ProtoDecimal.FromBig(FullInt.Parse(sb.ToString(), CultureInfo.InvariantCulture), scale);
        }
    }
}
#endif
