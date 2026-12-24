using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ExtendedNumerics;

namespace FullNumerics.DecimalBenchmarks
{
    /// <summary>One operation of one library: a row (Op) and a column (Impl) of the quick table.</summary>
    internal sealed class Case
    {
        public string Op = "", Impl = "";
        public Action Run = () => { };
        public override string ToString() => Op + " / " + Impl;
    }

    /// <summary>
    /// The cases, shared by the quick timer and BenchmarkDotNet. Results go to static sinks so that the
    /// JIT keeps the work; libmpdec writes into one reused number.
    /// </summary>
    internal static class Cases
    {
        public static FullDecimal SinkD;
        public static decimal SinkM;
        public static string SinkS = "";
        public static BigDecimal SinkE;
        public static int SinkI;

        public const string FD = "FullDecimal", Dec = "decimal", Mpdec = "libmpdec", Ext = "ExtNum";
        public static readonly string[] Impls = { FD, Dec, Mpdec, Ext };

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static List<Case> All()
        {
            var list = new List<Case>();
            void Add(string op, string impl, Action run) => list.Add(new Case { Op = op, Impl = impl, Run = run });
            bool mpd = HasMpdec();

            // ---- money: 19 significant digits or fewer, scales 2..4 (the decimal range)
            {
                FullDecimal a = FullDecimal.Parse("12345.6789", Inv), b = FullDecimal.Parse("3.14", Inv), c = FullDecimal.Parse("987654321.25", Inv);
                FullDecimal p = FullDecimal.Parse("1234567890123.456789", Inv);
                decimal ma = 12345.6789m, mb = 3.14m, mc = 987654321.25m, mp = 1234567890123.456789m;
                Add("money a + b", FD, () => SinkD = a + b);
                Add("money a + b", Dec, () => SinkM = ma + mb);
                Add("money a * b", FD, () => SinkD = a * b);
                Add("money a * b", Dec, () => SinkM = ma * mb);
                Add("money a / b", FD, () => SinkD = a / b);
                Add("money a / b", Dec, () => SinkM = ma / mb);
                Add("money a / b * c", FD, () => SinkD = a / b * c);
                Add("money a / b * c", Dec, () => SinkM = ma / mb * mc);
                Add("money a < c", FD, () => SinkI = a < c ? 1 : 0);
                Add("money a < c", Dec, () => SinkI = ma < mc ? 1 : 0);
                Add("money Round(p, 2)", FD, () => SinkD = FullDecimal.Round(p, 2));
                Add("money Round(p, 2)", Dec, () => SinkM = Math.Round(mp, 2));
                Add("money ToString()", FD, () => SinkS = p.ToString(Inv));
                Add("money ToString()", Dec, () => SinkS = mp.ToString(Inv));
                Add("money ToString(\"N2\")", FD, () => SinkS = p.ToString("N2", Inv));
                Add("money ToString(\"N2\")", Dec, () => SinkS = mp.ToString("N2", Inv));
                Add("money ToString(\"F2\")", FD, () => SinkS = p.ToString("F2", Inv));
                Add("money ToString(\"F2\")", Dec, () => SinkS = mp.ToString("F2", Inv));
                Add("money Parse", FD, () => SinkD = FullDecimal.Parse("1234567890123.456789", Inv));
                Add("money Parse", Dec, () => SinkM = decimal.Parse("1234567890123.456789", Inv));
                Add("money GetHashCode", FD, () => SinkI = p.GetHashCode());
                Add("money GetHashCode", Dec, () => SinkI = mp.GetHashCode());
            }

            // ---- many words: operands of n·19 digits, half after the point; division to that size
            foreach (int words in new[] { 4, 16, 64, 256 })
            {
                int digits = words * 19;
                var rnd = new Random(words);
                FullDecimal a = Random(rnd, digits, digits / 2), b = Random(rnd, digits, digits / 2), bs = Random(rnd, digits, digits / 2 + 7);
                string tag = $"{digits,5} digits";
                Add($"{tag} a + b", FD, () => SinkD = a + b);
                Add($"{tag} a + b (scales apart)", FD, () => SinkD = a + bs);
                Add($"{tag} a * b", FD, () => SinkD = a * b);
                Add($"{tag} Divide(a, b, {digits})", FD, () => SinkD = FullDecimal.Divide(a, b, digits));
                Add($"{tag} Round(a, 2)", FD, () => SinkD = FullDecimal.Round(a, 2));
                Add($"{tag} ToString()", FD, () => SinkS = a.ToString(Inv));
                Add($"{tag} Parse", FD, () => SinkD = FullDecimal.Parse(a.ToString(Inv), Inv));
#if NET
                if (mpd)
                {
                    IntPtr exact = LibMpdec.NewContext(LibMpdec.MaxPrec), ctx = LibMpdec.NewContext(digits), r = LibMpdec.mpd_qnew();
                    IntPtr ma = LibMpdec.New(a, exact), mb = LibMpdec.New(b, exact), mbs = LibMpdec.New(bs, exact), q2 = LibMpdec.New(FullDecimal.Parse("0.01", Inv), exact);
                    Add($"{tag} a + b", Mpdec, () => LibMpdec.mpd_qadd(r, ma, mb, exact, out _));
                    Add($"{tag} a + b (scales apart)", Mpdec, () => LibMpdec.mpd_qadd(r, ma, mbs, exact, out _));
                    Add($"{tag} a * b", Mpdec, () => LibMpdec.mpd_qmul(r, ma, mb, exact, out _));
                    Add($"{tag} Divide(a, b, {digits})", Mpdec, () => LibMpdec.mpd_qdiv(r, ma, mb, ctx, out _));
                    Add($"{tag} Round(a, 2)", Mpdec, () => LibMpdec.mpd_qquantize(r, ma, q2, exact, out _));
                    Add($"{tag} ToString()", Mpdec, () => SinkS = LibMpdec.ToSci(ma));
                }
#endif
                BigDecimal.Precision = digits;
                BigDecimal.AlwaysTruncate = false;
                BigDecimal ea = BigDecimal.Parse(a.ToString(Inv)), eb = BigDecimal.Parse(b.ToString(Inv)), ebs = BigDecimal.Parse(bs.ToString(Inv));
                Add($"{tag} a + b", Ext, () => SinkE = BigDecimal.Add(ea, eb));
                Add($"{tag} a + b (scales apart)", Ext, () => SinkE = BigDecimal.Add(ea, ebs));
                Add($"{tag} a * b", Ext, () => SinkE = BigDecimal.Multiply(ea, eb));
                Add($"{tag} Divide(a, b, {digits})", Ext, () => SinkE = BigDecimal.Divide(ea, eb, digits));
                Add($"{tag} ToString()", Ext, () => SinkS = ea.ToString());
            }

            // ---- functions at 19, 100 and 1000 digits (libmpdec has sqrt, exp, ln, log10, pow)
            foreach (int digits in new[] { 19, 100, 1000 })
            {
                FullDecimal x = FullDecimal.Parse("1.2345678901234567890123", Inv), y = FullDecimal.Parse("2.5", Inv), t = FullDecimal.Parse("0.7", Inv);
                string tag = $"{digits,4}-digit";
                Add($"{tag} Sqrt(x)", FD, () => SinkD = FullDecimal.Sqrt(x, digits));
                Add($"{tag} Exp(x)", FD, () => SinkD = FullDecimal.Exp(x, digits));
                Add($"{tag} Log(x)", FD, () => SinkD = FullDecimal.Log(x, digits, RoundingMode.HalfEven));
                Add($"{tag} Log10(x)", FD, () => SinkD = FullDecimal.Log10(x, digits));
                Add($"{tag} Pow(x, 2.5)", FD, () => SinkD = FullDecimal.Pow(x, y, digits));
                Add($"{tag} Sin(0.7)", FD, () => SinkD = FullDecimal.Sin(t, digits));
                Add($"{tag} Atan(0.7)", FD, () => SinkD = FullDecimal.Atan(t, digits));
                Add($"{tag} Sinh(0.7)", FD, () => SinkD = FullDecimal.Sinh(t, digits));
                Add($"{tag} Pi", FD, () => SinkD = FullDecimal.Pi(digits));
#if NET
                if (mpd)
                {
                    IntPtr exact = LibMpdec.NewContext(LibMpdec.MaxPrec), ctx = LibMpdec.NewContext(digits), r = LibMpdec.mpd_qnew();
                    IntPtr mx = LibMpdec.New(x, exact), my = LibMpdec.New(y, exact);
                    Add($"{tag} Sqrt(x)", Mpdec, () => LibMpdec.mpd_qsqrt(r, mx, ctx, out _));
                    Add($"{tag} Exp(x)", Mpdec, () => LibMpdec.mpd_qexp(r, mx, ctx, out _));
                    Add($"{tag} Log(x)", Mpdec, () => LibMpdec.mpd_qln(r, mx, ctx, out _));
                    Add($"{tag} Log10(x)", Mpdec, () => LibMpdec.mpd_qlog10(r, mx, ctx, out _));
                    Add($"{tag} Pow(x, 2.5)", Mpdec, () => LibMpdec.mpd_qpow(r, mx, my, ctx, out _));
                }
#endif
            }
            return list;
        }

        private static bool HasMpdec()
        {
#if NET
            return LibMpdec.Available;
#else
            return false;
#endif
        }

        private static FullDecimal Random(Random rnd, int digits, int scale)
        {
            var sb = new StringBuilder(digits);
            sb.Append((char)('1' + rnd.Next(9)));
            for (int i = 1; i < digits; i++) sb.Append((char)('0' + rnd.Next(10)));
            return new FullDecimal(FullInt.Parse(sb.ToString(), Inv), scale);
        }
    }
}
