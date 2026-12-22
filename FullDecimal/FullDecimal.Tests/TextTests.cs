using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using FullNumerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FullNumerics.DecimalTests;

// Stage 8: decimal's formats, number styles and cultures. Inside decimal's range every format in
// every culture is checked against decimal itself; outside it, against the rounding operations
// (a format rounds half away from zero: RoundingMode.HalfUp) and against the round trip.
[TestClass]
public class TextTests
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static CultureInfo[] Cultures()
    {
        var list = new List<CultureInfo> { Inv };
        foreach (var c in CultureInfo.GetCultures(CultureTypes.AllCultures))
        {
            try
            {
                _ = c.NumberFormat.NegativeSign;
                list.Add(c);
            }
            catch (NotSupportedException) { }   // .NET Framework's neutral cultures
        }
        return list.ToArray();
    }

    private static CultureInfo[] FewCultures() => new[] { "", "en-US", "fr-FR", "de-DE", "de-CH", "uk-UA", "ar-SA", "hi-IN", "fa-IR", "sv-SE", "es-ES", "ja-JP", "my-MM" }
        .Select(n => { try { return new CultureInfo(n); } catch (CultureNotFoundException) { return Inv; } }).Distinct().ToArray();

    private static decimal RandomDecimal(Random r)
    {
        int bits = r.Next(1, 97);
        ulong lo = (ulong)r.Next() << 33 ^ (ulong)r.Next() << 2 ^ (ulong)r.Next(4);
        uint hi = (uint)r.Next() << 1 ^ (uint)r.Next(2);
        if (bits < 64) { lo &= (1UL << bits) - 1; hi = 0; }
        else if (bits < 96) hi &= (1u << (bits - 64)) - 1;
        byte scale = (byte)r.Next(29);
        return new decimal((int)lo, (int)(lo >> 32), (int)hi, r.Next(2) == 0, scale);
    }

    private static List<decimal> DecimalValues(Random r, int randomCount)
    {
        var v = new List<decimal>
        {
            0m, 0.0m, 0.000m, new decimal(0, 0, 0, false, 28), 1m, -1m, 1.50m, -1.50m, 0.5m, -0.5m, 0.05m, 0.005m, -0.0049m,
            1.505m, 2.5m, -2.5m, 999.995m, 9.9995m, 99999.5m, 123456.789m, -1234567.891m, 0.0000123m, 0.000123m, 12345m, 100000m,
            decimal.MaxValue, decimal.MinValue, 0.0000000000000000000000000001m, 1234567890123456789012345678m,
            0.9999999999999999999999999999m, 0.45m, 0.0005m, 5e-7m,
        };
        for (int i = 0; i < randomCount; i++) v.Add(RandomDecimal(r));
        return v;
    }

    private static string Try(Func<string> f)
    {
        try { return f(); }
        catch (Exception e) { return "!" + e.GetType().Name; }
    }

    private sealed class Mismatches
    {
        private readonly List<string> _first = new List<string>();
        public int Count, Checks;

        public void Check(string expected, string actual, string what)
        {
            Checks++;
            if (expected == actual) return;
            Count++;
            if (_first.Count < 25) _first.Add($"{what}: expected [{expected}] got [{actual}]");
        }

        public void Assert(string name)
        {
            if (Count > 0) Microsoft.VisualStudio.TestTools.UnitTesting.Assert.Fail($"{name}: {Count} of {Checks} differ\n" + string.Join("\n", _first));
            Console.WriteLine($"{name}: {Checks} checks");
        }
    }

    private static readonly string[] StandardFormats =
    {
        null!, "", "G", "g", "G0", "G1", "G2", "G3", "G5", "G10", "G28", "G29", "G30", "G100", "g4", "R", "r",
        "F", "F0", "F1", "F2", "F5", "F28", "F40", "f3", "N", "N0", "N1", "N3", "n2", "C", "C0", "C3", "c",
        "P", "P0", "P1", "P4", "p", "E", "E0", "E1", "E5", "E28", "E40", "e3", "D", "D5", "X", "x2", "B", "Z", "K3",
    };

    private static bool NetFrameworkDiffers(string? format)
    {
#if NETFRAMEWORK
        // .NET Framework's decimal rejects "R" and reads a precision above 99 as a custom format
        return format != null && format.Length > 0 && (format[0] == 'R' || format[0] == 'r' || format.Length > 3);
#else
        return false;
#endif
    }

    [TestMethod]
    public void StandardFormats_AsDecimal_EveryCulture()
    {
        var r = new Random(81);
        var m = new Mismatches();
        foreach (var c in Cultures())
        {
            foreach (decimal d in DecimalValues(r, 12))
            {
                var x = (FullDecimal)d;
                foreach (string f in StandardFormats)
                {
                    if (NetFrameworkDiffers(f)) continue;
                    m.Check(Try(() => d.ToString(f, c)), Try(() => x.ToString(f, c)), $"{d} \"{f}\" {c.Name}");
                }
            }
        }
        m.Assert("standard formats");
    }

    private static readonly string[] CustomFormats =
    {
        "0.00", "#,##0.0#", "0.###E+0", "00.00;(00.00);zero", "#", "0", "#.##", "0.0%", "0.0‰", "'x'0", "\\#0", "0,", "0,,.00",
        "#,##0,", ".00", "0.00;", ";-0.0", "##0.#e-00", "0E0", "0.0E-0", "#,#", "#,##0.00;(#,##0.00)", "0.000000000000000000000000000000",
        "#############################0.##############################", "0.#", "00000", "#0.0#;-#0.0#;\"nothing\"", "E+0", "e0#", "0e",
        "0.0E+", "0.0E+0000000000000", ";;", "abc", "%#", "0'.'0", "0.0.0", "0,0,0.0", "#,##0;;'z'", "$#,##0.00", "0\"a;b\"0;neg", "\\;0;n",
    };

    private const string Tokens = "0#.,%‰";
    private static readonly string[] MoreTokens = { "E0", "E+00", "e-0", "E", "'q'", "\"w\"", "\\x", " ", "-", "(", ")", ";", "00", "##", "#,#", "0.0", "+", "e" };

    private static string RandomFormat(Random r)
    {
        var sb = new StringBuilder();
        int n = r.Next(1, 9);
        for (int i = 0; i < n; i++)
        {
            if (r.Next(3) == 0) sb.Append(MoreTokens[r.Next(MoreTokens.Length)]);
            else sb.Append(Tokens[r.Next(Tokens.Length)]);
        }
        string s = sb.ToString();
        if (IsLetterDigits(s)) s = "'" + s;   // a letter and digits would be a standard format
        return s;
    }

    private static bool IsLetterDigits(string s) => s.Length > 0 && char.IsLetter(s[0]) && s.Skip(1).All(char.IsDigit);

    [TestMethod]
    public void CustomFormats_AsDecimal()
    {
        var r = new Random(82);
        var m = new Mismatches();
        var formats = new List<string>(CustomFormats);
        for (int i = 0; i < 1500; i++) formats.Add(RandomFormat(r));
        foreach (var c in FewCultures())
        {
            foreach (decimal d in DecimalValues(r, 20))
            {
                var x = (FullDecimal)d;
                foreach (string f in formats)
                    m.Check(Try(() => d.ToString(f, c)), Try(() => x.ToString(f, c)), $"{d} \"{f}\" {c.Name}");
            }
        }
        foreach (var c in Cultures())
        {
            decimal d = RandomDecimal(r);
            var x = (FullDecimal)d;
            foreach (string f in CustomFormats)
                m.Check(Try(() => d.ToString(f, c)), Try(() => x.ToString(f, c)), $"{d} \"{f}\" {c.Name}");
        }
        m.Assert("custom formats");
    }

    private static readonly NumberStyles[] Styles =
    {
        NumberStyles.Number, NumberStyles.Float, NumberStyles.Currency, NumberStyles.Any, NumberStyles.Integer, NumberStyles.None,
        NumberStyles.Number | NumberStyles.AllowExponent, NumberStyles.AllowDecimalPoint, NumberStyles.AllowThousands | NumberStyles.AllowLeadingSign,
        NumberStyles.AllowParentheses | NumberStyles.AllowTrailingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowDecimalPoint,
        NumberStyles.AllowCurrencySymbol | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
    };

    private static string JunkText(Random r, NumberFormatInfo n)
    {
        string[] parts =
        {
            "0", "1", "5", "9", "00", "123", "4567", n.NegativeSign, n.PositiveSign, "(", ")", n.CurrencySymbol, n.NumberDecimalSeparator,
            n.NumberGroupSeparator, n.CurrencyDecimalSeparator, n.CurrencyGroupSeparator, " ", "e", "E", "E-", "e+1", "\0", " ", "-", ".", ",",
        };
        var sb = new StringBuilder();
        int k = r.Next(1, 9);
        for (int i = 0; i < k; i++) sb.Append(parts[r.Next(parts.Length)]);
        return sb.ToString();
    }

    // decimal and FullDecimal agree on what parses; where decimal holds the value exactly, on the
    // value and the scale too
    [TestMethod]
    public void Parse_AsDecimal()
    {
        var r = new Random(83);
        var m = new Mismatches();
        string[] textFormats = { null!, "N", "N3", "F", "C", "C0", "E", "G5", "P1", "#,##0.00;(#,##0.00)" };
        foreach (var c in Cultures())
        {
            var texts = new List<string>();
            var values = DecimalValues(r, 3);
            for (int v = 0; v < 10; v++)
                foreach (string f in textFormats)
                    texts.Add(values[r.Next(values.Count)].ToString(f, c));
            for (int i = 0; i < 25; i++) texts.Add(JunkText(r, c.NumberFormat));
            foreach (string s in texts)
            {
                foreach (var style in Styles)
                {
                    string expected;
                    decimal dv = 0;
                    try
                    {
                        dv = decimal.Parse(s, style, c);
                        expected = "ok";
                    }
                    catch (OverflowException) { continue; }   // FullDecimal's range is larger
                    catch (FormatException) { expected = "format"; }
                    string actual;
                    FullDecimal fv = default;
                    try
                    {
                        fv = FullDecimal.Parse(s, style, c);
                        actual = "ok";
                    }
                    catch (FormatException) { actual = "format"; }
                    catch (OverflowException) { actual = "overflow"; }
#if NETFRAMEWORK
                    // .NET 8 reads a space for a no-break group separator (fr-FR); .NET Framework does not
                    if (expected == "format" && actual == "ok" && s.Contains(" ")
                        && (c.NumberFormat.NumberGroupSeparator + c.NumberFormat.CurrencyGroupSeparator).IndexOfAny(new[] { '\u00A0', '\u202F' }) >= 0)
                        continue;
#endif
                    m.Check(expected, actual, $"[{s}] {style} {c.Name}");
                    if (expected == "ok" && actual == "ok" && fv.Scale >= 0 && fv.Scale <= 28 && fv.Precision <= 28)
                        m.Check(Show((FullDecimal)dv), Show(fv), $"value [{s}] {style} {c.Name}");
                    bool ok = FullDecimal.TryParse(s, style, c, out var tv);
                    m.Check(actual == "ok" ? "True " + Show(fv) : "False " + Show(default), ok + " " + Show(tv), $"TryParse [{s}] {style} {c.Name}");
                }
            }
        }
        m.Assert("parse");
    }

    private static string Show(FullDecimal x) => x.Mantissa.ToString(Inv) + "e" + (-x.Scale).ToString(Inv);

    private static FullDecimal RandomFull(Random r)
    {
        int digits = r.Next(1, 120);
        var sb = new StringBuilder();
        if (r.Next(2) == 0) sb.Append('-');
        sb.Append((char)('1' + r.Next(9)));
        for (int i = 1; i < digits; i++) sb.Append((char)('0' + r.Next(10)));
        if (r.Next(6) == 0) sb.Append('5');   // a tie somewhere for the roundings
        int scale = r.Next(4) switch
        {
            0 => r.Next(-40, 160),
            1 => r.Next(-2000, 2000),
            2 => r.Next(2) == 0 ? FullDecimal.MaxScale - r.Next(200) : -FullDecimal.MaxScale + r.Next(200),
            _ => r.Next(0, 30),
        };
        var m = FullInt.Parse(sb.ToString(), Inv);
        return FullDecimal.Parse(m.ToString(Inv) + "E" + (-scale).ToString(Inv), Inv);
    }

    [TestMethod]
    public void RoundTrip_EveryCulture()
    {
        var r = new Random(84);
        var m = new Mismatches();
        foreach (var c in Cultures())
        {
            for (int i = 0; i < 15; i++)
            {
                FullDecimal x = i == 0 ? FullDecimal.Zero : RandomFull(r);
                if (i == 1) x = FullDecimal.Parse("0E-" + FullDecimal.MaxScale, Inv);
                foreach (string? f in new[] { null, "", "G", "R" })
                {
                    string text = x.ToString(f, c);
                    m.Check(Show(x), Try(() => Show(FullDecimal.Parse(text, c))), $"{x.ToString(Inv)} \"{f}\" {c.Name} [{text}]");
                }
                m.Check(Show(x), Show(FullDecimal.Parse(x.ToString(c), NumberStyles.Float | NumberStyles.AllowThousands, c)), $"Float {c.Name}");
            }
        }
        m.Assert("round trip");
    }

    // outside decimal's range: every rounding format is the rounding operation with HalfUp, and the
    // custom format engine agrees with the standard one
    [TestMethod]
    public void BigValues_FormatsAreRoundings()
    {
        var r = new Random(85);
        var m = new Mismatches();
        for (int i = 0; i < 1500; i++)
        {
            FullDecimal x = RandomFull(r);
            if (Math.Abs(x.Scale) > 3000) x = FullDecimal.Parse(x.Mantissa.ToString(Inv) + "E" + r.Next(-300, 300).ToString(Inv), Inv);
            int n = r.Next(0, 60);
            string where = x.ToString(Inv) + " n=" + n;
            m.Check(Show(FullDecimal.Round(x, n, RoundingMode.HalfUp)), Show(FullDecimal.Parse(x.ToString("F" + n, Inv), Inv)), "F " + where);
            m.Check(x.ToString("F" + n, Inv), x.ToString("N" + n, Inv).Replace(",", ""), "N " + where);
            m.Check(x.ToString("N" + n, Inv), x.ToString("#,##0" + (n > 0 ? "." + new string('0', n) : ""), Inv), "custom N " + where);
            m.Check(x.ToString("F" + n, Inv), x.ToString("0" + (n > 0 ? "." + new string('0', n) : ""), Inv), "custom F " + where);
            FullDecimal sig = FullDecimal.RoundToPrecision(x, n + 1, RoundingMode.HalfUp);
            m.Check(Value(sig), Value(FullDecimal.Parse(x.ToString("E" + n, Inv), Inv)), "E " + where);
            m.Check(Value(sig), Value(FullDecimal.Parse(x.ToString("0." + new string('#', n) + "E+0", Inv), Inv)), "custom E " + where);
            if (n > 0)
                m.Check(Value(FullDecimal.RoundToPrecision(x, n, RoundingMode.HalfUp)), Value(FullDecimal.Parse(x.ToString("G" + n, Inv), Inv)), "G " + where);
            m.Check(Value(x), Value(FullDecimal.Parse(x.ToString("G0", Inv), Inv)), "G0 " + where);
            m.Check(Value(FullDecimal.Round(x, 4, RoundingMode.HalfUp)), Value(FullDecimal.Parse(x.ToString("0.00##", Inv), Inv)), "0.00## " + where);
        }
        m.Assert("big values");
    }

    private static string Value(FullDecimal x) => Show(x.StripTrailingZeros());

    [TestMethod]
    public void TextForm_Examples()
    {
        var fr = new CultureInfo("fr-FR");
        var uk = new CultureInfo("uk-UA");
        Assert.AreEqual("1.50", FullDecimal.Parse("1.50", Inv).ToString(Inv));
        Assert.AreEqual("1,50", FullDecimal.Parse("1,50", fr).ToString(fr));
        Assert.AreEqual("-1234567,891", FullDecimal.Parse("-1234567.891", Inv).ToString(uk));
        Assert.AreEqual("1E+3", FullDecimal.Parse("1E+3", Inv).ToString(Inv));
        Assert.AreEqual("1,2E+4", FullDecimal.Parse("1.2E+4", Inv).ToString(fr));
        Assert.AreEqual("1e-29", FullDecimal.Parse("1E-29", Inv).ToString("g", Inv));
        Assert.AreEqual("1000", FullDecimal.Parse("1E+3", Inv).ToString("G0", Inv));
        Assert.AreEqual("1E+40", FullDecimal.Parse("1E+40", Inv).ToString("G0", Inv));
        Assert.AreEqual("1,000.00", FullDecimal.Parse("1E+3", Inv).ToString("N2", Inv));
        Assert.AreEqual("0.00", FullDecimal.Parse("-1E-1073741760", Inv).ToString("F2", Inv));
        Assert.AreEqual("-1.000E-1073741760", FullDecimal.Parse("-1E-1073741760", Inv).ToString("E3", Inv));
        Assert.AreEqual("123,456,789,012,345,678,901,234,567,890.12", FullDecimal.Parse("123456789012345678901234567890.115", Inv).ToString("N2", Inv));
        Assert.AreEqual("12,345,678,901,234,567,890,123,456,789,012.3%", FullDecimal.Parse("123456789012345678901234567890.123", Inv).ToString("#,##0.0%", Inv));
        Assert.ThrowsException<OverflowException>(() => FullDecimal.Parse("1E+1073741760", Inv).ToString("F0", Inv));
        Assert.AreEqual(FullDecimal.Parse("1E+3", Inv), FullDecimal.Parse("1e3"));   // the default style takes an exponent
        Assert.AreEqual(-3, FullDecimal.Parse(" 1e3 ", NumberStyles.Float, Inv).Scale);
        Assert.AreEqual(2, FullDecimal.Parse("(1,234.50)", NumberStyles.Any, Inv).Scale);
        Assert.AreEqual(FullDecimal.Parse("-1234.50", Inv), FullDecimal.Parse("(1,234.50)", NumberStyles.Any, Inv));
        Assert.AreEqual(2, FullDecimal.Parse("-0.00", Inv).Scale);
        Assert.IsFalse(FullDecimal.Parse("-0.00", Inv).IsNegative);
        Assert.AreEqual("12345678901234567890123456789012345678.5", FullDecimal.Parse("12345678901234567890123456789012345678.5", Inv).ToString(Inv));
    }

    [TestMethod]
    public void Errors_AndFormatting_Api()
    {
        var x = FullDecimal.Parse("1234.5", Inv);
        Assert.ThrowsException<FormatException>(() => x.ToString("D", Inv));
        Assert.ThrowsException<FormatException>(() => x.ToString("X", Inv));
        Assert.ThrowsException<FormatException>(() => x.ToString("F1000000000", Inv));
        Assert.ThrowsException<ArgumentException>(() => FullDecimal.Parse("1", NumberStyles.HexNumber, Inv));
        Assert.ThrowsException<ArgumentException>(() => FullDecimal.TryParse("1", NumberStyles.HexNumber, Inv, out _));
        Assert.ThrowsException<ArgumentException>(() => FullDecimal.Parse("1", (NumberStyles)0x10000, Inv));
        Assert.ThrowsException<ArgumentNullException>(() => FullDecimal.Parse((string)null!, Inv));
        Assert.ThrowsException<OverflowException>(() => FullDecimal.Parse("1E+9999999999999999", Inv));

        Span<char> small = stackalloc char[5];
        Assert.IsFalse(x.TryFormat(small, out int w, "N2".AsSpan(), Inv));
        Assert.AreEqual(0, w);
        Span<char> big = stackalloc char[20];
        Assert.IsTrue(x.TryFormat(big, out w, "N2".AsSpan(), Inv));
        Assert.AreEqual("1,234.50", big.Slice(0, w).ToString());
        Assert.IsTrue(x.TryFormat(big, out w, default, Inv));
        Assert.AreEqual("1234.5", big.Slice(0, w).ToString());

        IFormattable f = x;
        Assert.AreEqual("1.234,50", f.ToString("N2", new CultureInfo("de-DE")));
        Assert.AreEqual("1234.50 + 1E+3", string.Format(Inv, "{0:F2} + {1}", x, FullDecimal.Parse("1E3", Inv)));
#if NET8_0_OR_GREATER
        Assert.AreEqual("x = 1,234.50", string.Create(Inv, $"x = {x:N2}"));
#endif

        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("uk-UA");
            Assert.AreEqual("1234,5", x.ToString());
            Assert.AreEqual(x, FullDecimal.Parse("1234,5"));
            Assert.IsTrue(FullDecimal.TryParse("1 234,5", out var y) && y == x);
        }
        finally { CultureInfo.CurrentCulture = saved; }
    }
}
