using System.Globalization;

namespace FullNumerics.DecimalTests;

/// <summary>The invariants of design §2.2, the text form, the hash, the accessors.</summary>
[TestClass]
public class CoreTests
{
    private static string Show(FullDecimal x) => VectorTests.Show(x);
    private static FullDecimal P(string s) => FullDecimal.Parse(s, CultureInfo.InvariantCulture);
    private static readonly FullInt Two96 = FullInt.One << 96;

    [TestMethod]
    public void DefaultIsZero()
    {
        FullDecimal z = default;
        Assert.IsTrue(z.IsZero);
        Assert.AreEqual(0, z.Sign);
        Assert.AreEqual(0, z.Scale);
        Assert.AreEqual("0", z.ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual(FullDecimal.Zero, z);
        Assert.AreEqual(z, P("0.000"));
        Assert.AreEqual(0, z.GetHashCode());
    }

    [TestMethod]
    public void CanonicalForm()
    {
        var big = new FullDecimal(Two96 + 5, 0);
        Assert.IsFalse(big.IsCompact);
        var small = big - new FullDecimal(Two96, 0);
        Assert.IsTrue(small.IsCompact);
        Assert.AreEqual("5", small.ToString(CultureInfo.InvariantCulture));
        Assert.IsTrue(new FullDecimal(Two96 - 1, 3).IsCompact);
        Assert.IsFalse(new FullDecimal(Two96, 3).IsCompact);
        Assert.IsFalse(new FullDecimal(-Two96, 3).IsCompact);
        Assert.IsTrue(new FullDecimal(-(Two96 - 1), 3).IsCompact);
        // a compact sum that overflows 96 bits goes big, and back
        var max = new FullDecimal(Two96 - 1, 0);
        var over = max + 1;
        Assert.IsFalse(over.IsCompact);
        Assert.IsTrue((over - 1).IsCompact);
        Assert.AreEqual(Show(max), Show(over - 1));
    }

    [TestMethod]
    public void ZeroHasNoSign()
    {
        var z = P("1.50") - P("1.5");
        Assert.AreEqual("0.00", z.ToString(CultureInfo.InvariantCulture));
        Assert.IsFalse(z.IsNegative);
        Assert.AreEqual(0, (-z).Sign);
        Assert.AreEqual("0.00", (-z).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0.000", (P("-0.0") * P("0.00")).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0.00", P("-0.00").ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0.00", ((FullDecimal)new decimal(0, 0, 0, true, 2)).ToString(CultureInfo.InvariantCulture));
        var bz = new FullDecimal(Two96, 0) - new FullDecimal(Two96, 0);
        Assert.IsTrue(bz.IsCompact && bz.IsZero && !bz.IsNegative);
    }

    [TestMethod]
    public void TextForm()
    {
        (string text, string mantissaScale, string back)[] cases =
        {
            ("1.50", "150e-2", "1.50"), ("-0.003", "-3e-3", "-0.003"), ("0.00", "0e-2", "0.00"),
            ("12", "12e0", "12"), ("1E+3", "1e3", "1E+3"), ("1.20E+4", "120e2", "1.20E+4"),
            ("150e-2", "150e-2", "1.50"), ("+.5", "5e-1", "0.5"), ("5.", "5e0", "5"),
            ("  -7  ", "-7e0", "-7"), ("0e5", "0e5", "0E+5"), ("1e-30", "1e-30", "1E-30"), ("1e-28", "1e-28", "0.0000000000000000000000000001"),
            ("15e-31", "15e-31", "1.5E-30"), ("0e-28", "0e-28", "0.0000000000000000000000000000"), ("0e-29", "0e-29", "0E-29"),
            ("123456789012345678901234567890123e-60", "123456789012345678901234567890123e-60", "0.000000000000000000000000000123456789012345678901234567890123"),
            ("-1e-1073741760", "-1e-1073741760", "-1E-1073741760"),
            ("007.10", "710e-2", "7.10"), ("-1.5E-3", "-15e-4", "-0.0015"), ("1e+0", "1e0", "1"),
            ("79228162514264337593543950336", "79228162514264337593543950336e0", "79228162514264337593543950336"),
            ("-123456789012345678901234567890.12345", "-12345678901234567890123456789012345e-5", "-123456789012345678901234567890.12345"),
            ("1E+1073741760", "1e1073741760", "1E+1073741760"),
        };
        foreach (var (text, ms, back) in cases)
        {
            var x = P(text);
            Assert.AreEqual(ms, Show(x), text);
            Assert.AreEqual(back, x.ToString(CultureInfo.InvariantCulture), text);
            Assert.AreEqual(ms, Show(P(x.ToString(CultureInfo.InvariantCulture))), "round trip " + text);
        }
        Assert.AreEqual(1073741760, P("1e-1073741760").Scale);
    }

    [TestMethod]
    public void ParseRejects()
    {
        foreach (string bad in new[] { "", " ", "-", "+", ".", "1e", "e5", "1.2.3", "1e+", "--1", "1 2", "0x10", "NaN", "Infinity", "1e5.0", "١" })
        {
            Assert.IsFalse(FullDecimal.TryParse(bad, CultureInfo.InvariantCulture, out var r), bad);
            Assert.AreEqual(FullDecimal.Zero, r);
            Assert.ThrowsException<FormatException>(() => FullDecimal.Parse(bad, CultureInfo.InvariantCulture), bad);
        }
        foreach (string over in new[] { "1E+2147483648", "1e-1073741761", "1e1073741761", "1e99999999999999999999999", "0.5e-1073741760" })
        {
            Assert.IsFalse(FullDecimal.TryParse(over, CultureInfo.InvariantCulture, out _), over);
            Assert.ThrowsException<OverflowException>(() => FullDecimal.Parse(over, CultureInfo.InvariantCulture), over);
        }
        Assert.AreEqual(new FullDecimal(15, 0), FullDecimal.Parse("1,5", CultureInfo.InvariantCulture));   // a group separator, as decimal.Parse
        Assert.ThrowsException<ArgumentNullException>(() => FullDecimal.Parse((string)null!, CultureInfo.InvariantCulture));
        Assert.IsFalse(FullDecimal.TryParse((string?)null, CultureInfo.InvariantCulture, out _));
    }

    [TestMethod]
    public void ScaleChecked()
    {
        Assert.ThrowsException<OverflowException>(() => new FullDecimal(1, FullDecimal.MaxScale + 1));
        Assert.ThrowsException<OverflowException>(() => new FullDecimal(FullInt.One, -FullDecimal.MaxScale - 1));
        var a = new FullDecimal(1, FullDecimal.MaxScale);
        Assert.ThrowsException<OverflowException>(() => a * new FullDecimal(1, 1));
        Assert.ThrowsException<OverflowException>(() => new FullDecimal(Two96, -FullDecimal.MaxScale) * new FullDecimal(Two96, -1));
        Assert.AreEqual(FullDecimal.MaxScale, (a * 1).Scale);
        // a far alignment with a zero builds no 10^k
        Assert.AreEqual(Show(new FullDecimal(5, -FullDecimal.MaxScale)), Show(new FullDecimal(0, -FullDecimal.MaxScale) + new FullDecimal(5, -FullDecimal.MaxScale)));
    }

    [TestMethod]
    public void Conversions()
    {
        Assert.AreEqual("-9223372036854775808e0", Show(long.MinValue));
        Assert.AreEqual("18446744073709551615e0", Show(ulong.MaxValue));
        Assert.AreEqual("4294967295e0", Show(uint.MaxValue));
        Assert.AreEqual("-1e0", Show(-1));
        Assert.AreEqual("200e0", Show((byte)200));
        FullInt big = FullInt.Parse("-123456789012345678901234567890123456789");
        Assert.AreEqual("-123456789012345678901234567890123456789e0", Show(big));
        Assert.AreEqual("79228162514264337593543950335e-28", Show(new decimal(-1, -1, -1, false, 28)));
        Assert.AreEqual("-150e-2", Show(-1.50m));
        Assert.AreEqual("-9223372036854775808e5", Show(new FullDecimal(long.MinValue, -5)));
        Assert.IsTrue(5 + P("0.5") == P("5.5"));
        Assert.IsTrue(P("2.00") == 2);
        Assert.IsTrue(P("2.5") > 2L);
        Assert.IsTrue(1.25m < P("1.251"));
        Assert.ThrowsException<ArgumentNullException>(() => (FullDecimal)(FullInt)null!);
    }

    [TestMethod]
    public void MantissaIsNeverShared()
    {
        var m = FullInt.Parse("123456789012345678901234567890123456789");
        var x = new FullDecimal(m, 5);
        FullInt.Add(m, m, FullInt.One);            // the caller changes its number in place
        Assert.AreEqual("1234567890123456789012345678901234.56789", x.ToString(CultureInfo.InvariantCulture));
        var got = x.Mantissa;
        FullInt.Add(got, got, FullInt.One);        // and the one it got back
        Assert.AreEqual("1234567890123456789012345678901234.56789", x.ToString(CultureInfo.InvariantCulture));
        FullDecimal y = m;
        FullInt.Add(m, m, FullInt.One);
        Assert.AreEqual("123456789012345678901234567890123456790", y.ToString(CultureInfo.InvariantCulture));
    }

    [TestMethod]
    public void Hash()
    {
        string[][] equal =
        {
            new[] { "1.5", "1.50", "1.500000000000000000000000000000000000000000000000" },
            new[] { "1", "1.0000000000000000000000000000000000000000000000000000", "1e0", "10e-1" },
            new[] { "-1", "-1.0000000000000000000000000000000000000000000000000000" },
            new[] { "100", "1E+2", "10E+1", "100.000" },
            new[] { "79228162514264337593543950336", "7.9228162514264337593543950336E+28", "79228162514264337593543950336.000" },
            new[] { "-123456789012345678901234567890123456789", "-123456789012345678901234567890123456789.0000000000" },
            new[] { "1e-200", "1.000e-200", "0.1e-199" },
            new[] { "3e300", "30e299", "3000.00e297" },
        };
        foreach (var group in equal)
        {
            int h = P(group[0]).GetHashCode();
            foreach (string s in group)
            {
                Assert.AreEqual(P(group[0]), P(s), s);
                Assert.AreEqual(h, P(s).GetHashCode(), s);
            }
        }
        Assert.AreNotEqual(P("1.5").GetHashCode(), P("-1.5").GetHashCode());
        Assert.AreNotEqual(P("1.5").GetHashCode(), P("15").GetHashCode());
    }

    [TestMethod]
    public void Accessors()
    {
        var x = P("-12.300");
        Assert.AreEqual(3, x.Scale);
        Assert.AreEqual(-1, x.Sign);
        Assert.IsTrue(x.IsNegative);
        Assert.AreEqual(5L, x.Precision);
        Assert.AreEqual("-12300", x.Mantissa.ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual(1L, P("0.000").Precision);
        Assert.AreEqual(29L, P("79228162514264337593543950336").Precision);
        Assert.AreEqual(39L, P("-1.23456789012345678901234567890123456789").Precision);
        Assert.AreEqual("12.3", P("12.300").StripTrailingZeros().ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("1E+2", P("100").StripTrailingZeros().ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0", P("0.000").StripTrailingZeros().ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("1E+40", P("10000000000000000000000000000000000000000").StripTrailingZeros().ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("-1.2345678901234567890123456789", P("-1.23456789012345678901234567890000000000000000").StripTrailingZeros().ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual(Show(P("1.5")), Show(FullDecimal.Abs(P("-1.5"))));
        Assert.AreEqual("-1.50", FullDecimal.Max(P("-1.50"), P("-1.5")).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("2", FullDecimal.Max(P("-1.50"), 2).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual(-1, FullDecimal.Compare(P("1e-1073741760"), P("1e1073741760")));
        Assert.AreEqual(1, P("1.5").CompareTo((object?)null));
        Assert.ThrowsException<ArgumentException>(() => P("1.5").CompareTo((object)1.5m));
        Assert.IsFalse(P("1.5").Equals((object)1.5m));
    }

    // stage 11d: compact values whose scales differ by at most 9 are aligned in 128 bits directly;
    // against the sign of the exact difference, near 2^96 and with equal values of different scales
    [TestMethod]
    public void CompareCompactNearScales()
    {
        var rnd = new Random(1104);
        FullInt Mantissa()
        {
            switch (rnd.Next(4))
            {
                case 0: return rnd.Next(0, 1000);
                case 1: return (((FullInt)rnd.Next() << 31) + rnd.Next());
                case 2: return Two96 - 1 - rnd.Next(0, 1000);
                default: return ((((FullInt)rnd.Next() << 31) + rnd.Next()) << 32) + rnd.Next();
            }
        }
        for (int i = 0; i < 20000; i++)
        {
            int sa = rnd.Next(-30, 30), sb = sa + rnd.Next(-10, 11);
            FullInt ma = Mantissa(), mb;
            if (rnd.Next(4) == 0 && sb >= sa && sb - sa <= 9)
            {
                mb = ma * FullInt.Pow(10, sb - sa);            // the same value, more digits
                if (mb >= Two96) mb = ma;
            }
            else mb = Mantissa();
            if (rnd.Next(2) == 0) ma = -ma;
            if (rnd.Next(2) == 0) mb = -mb;
            var a = new FullDecimal(ma, sa);
            var b = new FullDecimal(mb, sb);
            int expected = (a - b).Sign;
            Assert.AreEqual(expected, FullDecimal.Compare(a, b), $"{Show(a)} vs {Show(b)}");
            Assert.AreEqual(-expected, FullDecimal.Compare(b, a), $"{Show(b)} vs {Show(a)}");
            Assert.AreEqual(expected == 0, a.Equals(b));
            int mag = FullDecimal.CompareMagnitudes(in a, in b);
            Assert.AreEqual((FullDecimal.Abs(a) - FullDecimal.Abs(b)).Sign, mag);
            if (expected == 0) Assert.AreEqual(a.GetHashCode(), b.GetHashCode());
        }
    }
}
