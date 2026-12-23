using System.Globalization;

namespace FullNumerics.DecimalTests;

/// <summary>
/// Stage 6 conversions: to double / float correctly rounded (midpoints between neighbours tie to
/// even, the parser of .NET Core as a second oracle), from double / float shortest and exact, to
/// decimal (exact or rounded half to even, the largest scale that fits), to the integers truncated;
/// Truncate / Floor / Ceiling / Round / % against decimal.
/// </summary>
[TestClass]
public class ConversionTests
{
    private static string Show(FullDecimal x) => VectorTests.Show(x);
    private static FullDecimal P(string s) => FullDecimal.Parse(s, CultureInfo.InvariantCulture);
    private static readonly FullDecimal Half = P("0.5");

    private static double RandomDouble(Random rnd)
    {
        while (true)
        {
            long bits = ((long)rnd.Next() << 33) ^ ((long)rnd.Next() << 2) ^ rnd.Next(4);
            double d = BitConverter.Int64BitsToDouble(bits);
            if (!double.IsNaN(d) && !double.IsInfinity(d)) return d;
        }
    }

    private static double Next(double d) => BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(d) + 1);   // d ≥ 0, finite

    [TestMethod]
    public void ToDoubleMidpointsTieToEven()
    {
        var rnd = new Random(622);
        for (int i = 0; i < 20000; i++)
        {
            double a = Math.Abs(RandomDouble(rnd));
            if (i % 4 == 0) a = BitConverter.Int64BitsToDouble(rnd.Next(0, 1 << 30));          // subnormals
            if (i % 4 == 1) a = BitConverter.Int64BitsToDouble(0x7FEFFFFFFFFFFFFFL - rnd.Next(1000));   // near the top
            double b = Next(a);
            if (double.IsInfinity(b)) continue;
            FullDecimal ea = FullDecimal.FromDoubleExact(a), eb = FullDecimal.FromDoubleExact(b);
            Assert.AreEqual(a, (double)ea, "exact a");
            Assert.AreEqual(b, (double)eb, "exact b");
            FullDecimal mid = (ea + eb) * Half;
            double even = (BitConverter.DoubleToInt64Bits(a) & 1) == 0 ? a : b;
            Assert.AreEqual(even, (double)mid, $"midpoint of {a:R}");
            Assert.AreEqual(-even, (double)(-mid), "negative midpoint");
            // just off the midpoint: the nearer neighbour
            FullDecimal tiny = new FullDecimal(1, Math.Max(eb.Scale, ea.Scale) + 5);
            Assert.AreEqual(b, (double)(mid + tiny), "above");
            Assert.AreEqual(a, (double)(mid - tiny), "below");
        }
        // past the largest double: halfway to 2^1024 rounds to infinity
        FullDecimal max = FullDecimal.FromDoubleExact(double.MaxValue);
        FullDecimal ulp = FullDecimal.FromDoubleExact(Math.Pow(2, 971));   // the last step below 2^1024
        Assert.AreEqual(double.MaxValue, (double)(max + ulp * P("0.49")));
        Assert.AreEqual(double.PositiveInfinity, (double)(max + ulp * Half));
        Assert.AreEqual(double.NegativeInfinity, (double)(-(max + ulp)));
        // half the smallest subnormal ties to zero, a bit more rounds up
        FullDecimal eps = FullDecimal.FromDoubleExact(double.Epsilon);
        Assert.AreEqual(0.0, (double)(eps * Half));
        Assert.AreEqual(double.Epsilon, (double)(eps * P("0.5000001")));
        Assert.AreEqual(0.0, (double)P("1e-400"));
        Assert.AreEqual(double.PositiveInfinity, (double)P("1e400"));
        Assert.AreEqual(double.PositiveInfinity, (double)P("1E+1073741760"));
        Assert.AreEqual(0.0, (double)P("1e-1073741760"));
    }

#if NET
    [TestMethod]
    public void ToDoubleAgainstTheParser()
    {
        var rnd = new Random(6222);
        for (int i = 0; i < 100000; i++)
        {
            int digits = rnd.Next(1, 45);
            var sb = new System.Text.StringBuilder();
            sb.Append((char)('1' + rnd.Next(9)));
            for (int j = 1; j < digits; j++) sb.Append((char)('0' + rnd.Next(10)));
            int scale = rnd.Next(4) switch { 0 => rnd.Next(-30, 30), 1 => rnd.Next(280, 380), 2 => -rnd.Next(250, 330), _ => rnd.Next(1050, 1120) };
            var x = new FullDecimal(FullInt.Parse(sb.ToString()), scale);
            if (rnd.Next(2) == 0) x = -x;
            string text = x.ToString(CultureInfo.InvariantCulture);
            Assert.AreEqual(double.Parse(text, CultureInfo.InvariantCulture), (double)x, text);
            Assert.AreEqual(float.Parse(text, CultureInfo.InvariantCulture), (float)x, text);
        }
    }
#endif

    [TestMethod]
    public void ToFloatMidpointsTieToEven()
    {
        var rnd = new Random(6223);
        for (int i = 0; i < 20000; i++)
        {
            int bits = rnd.Next(0, 0x7F7FFFFF);
            if (i % 4 == 0) bits = rnd.Next(0, 1 << 23);                                         // subnormals
            float a = BitConverterSingle(bits), b = BitConverterSingle(bits + 1);
            FullDecimal ea = FullDecimal.FromDoubleExact(a), eb = FullDecimal.FromDoubleExact(b);
            Assert.AreEqual(a, (float)ea);
            FullDecimal mid = (ea + eb) * Half;
            float even = (bits & 1) == 0 ? a : b;
            Assert.AreEqual(even, (float)mid, $"midpoint of {a:R}");
            FullDecimal tiny = new FullDecimal(1, Math.Max(eb.Scale, ea.Scale) + 5);
            Assert.AreEqual(b, (float)(mid + tiny));
            Assert.AreEqual(a, (float)(mid - tiny));
        }
    }

    private static float BitConverterSingle(int bits) => BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);

#if NET
    // the platform's "R" (the operator on .NET 8) and our own search (netstandard2.0, net48) agree in
    // digits and scale
    [TestMethod]
    public void ShortestRoundTripMatchesR()
    {
        var rnd = new Random(1225);
        var buf = new byte[8];
        for (int i = 0; i < 100_000; i++)
        {
            rnd.NextBytes(buf);
            double d = BitConverter.ToDouble(buf, 0);
            if (i % 4 == 0) d = Math.Round(rnd.NextDouble() * Math.Pow(10, rnd.Next(-8, 25)), rnd.Next(0, 6));
            if (double.IsNaN(d) || double.IsInfinity(d)) continue;
            FullDecimal r = (FullDecimal)d, own = FullDecimal.ShortestRoundTrip(d, single: false);
            Assert.AreEqual(r.ToString(CultureInfo.InvariantCulture), own.ToString(CultureInfo.InvariantCulture), $"double {d:R}");
            float f = BitConverter.ToSingle(buf, 0);
            if (i % 4 == 1) f = (float)Math.Round(rnd.NextDouble() * Math.Pow(10, rnd.Next(-8, 12)), rnd.Next(0, 4));
            if (float.IsNaN(f) || float.IsInfinity(f)) continue;
            Assert.AreEqual(((FullDecimal)f).ToString(CultureInfo.InvariantCulture), FullDecimal.ShortestRoundTrip(f, single: true).ToString(CultureInfo.InvariantCulture), $"float {f:R}");
        }
    }
#endif

    [TestMethod]
    public void FromDouble()
    {
        var rnd = new Random(6224);
        for (int i = 0; i < 50000; i++)
        {
            double d = RandomDouble(rnd);
            if (i % 3 == 0) d = Math.Round(d % 1e6, rnd.Next(0, 8));
            FullDecimal x = (FullDecimal)d;
            Assert.AreEqual(d, (double)x, $"round trip {d:R}");
            Assert.AreEqual(d, (double)FullDecimal.FromDoubleExact(d), $"exact {d:R}");
            float f = (float)d;
            if (!float.IsInfinity(f)) Assert.AreEqual(f, (float)(FullDecimal)f, $"float {f:R}");
        }
        Assert.AreEqual("0.1", ((FullDecimal)0.1).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0.1", ((FullDecimal)0.1f).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0.1000000000000000055511151231257827021181583404541015625", FullDecimal.FromDoubleExact(0.1).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("1E+20", ((FullDecimal)1e20).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("100", ((FullDecimal)100.0).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0", ((FullDecimal)(-0.0)).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("5E-324", ((FullDecimal)double.Epsilon).ToString(CultureInfo.InvariantCulture));
        // one rule on every platform (audit I5): the shortest digits, the scale of .NET's round-trip text
        Assert.AreEqual("0.3333333333333333", ((FullDecimal)(1.0 / 3)).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("1.1805916207174113E+21", ((FullDecimal)Math.Pow(2, 70)).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("10000000000000000", ((FullDecimal)1e16).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("1E+17", ((FullDecimal)1e17).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("123456790", ((FullDecimal)123456789f).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("1E+9", ((FullDecimal)1e9f).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0.33333334", ((FullDecimal)(1f / 3)).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("9007199254740992", FullDecimal.FromDoubleExact(9007199254740992.0).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual(1074, FullDecimal.FromDoubleExact(double.Epsilon).Scale);
        Assert.ThrowsException<OverflowException>(() => (FullDecimal)double.NaN);
        Assert.ThrowsException<OverflowException>(() => (FullDecimal)double.PositiveInfinity);
        Assert.ThrowsException<OverflowException>(() => FullDecimal.FromDoubleExact(double.NegativeInfinity));
        Assert.ThrowsException<OverflowException>(() => (FullDecimal)float.NaN);
    }

    [TestMethod]
    public void ToDecimal()
    {
        var rnd = new Random(6225);
        FullDecimal two96 = new FullDecimal(FullInt.One << 96, 0);
        for (int i = 0; i < 100000; i++)
        {
            int digits = rnd.Next(1, 40);
            var sb = new System.Text.StringBuilder();
            sb.Append((char)('1' + rnd.Next(9)));
            for (int j = 1; j < digits; j++) sb.Append((char)('0' + rnd.Next(10)));
            int scale = rnd.Next(-5, 45);
            var x = new FullDecimal(FullInt.Parse(sb.ToString()), scale);
            if (rnd.Next(2) == 0) x = -x;
            decimal r;
            try { r = (decimal)x; }
            catch (OverflowException)
            {
                Assert.IsTrue(FullDecimal.Abs(FullDecimal.Round(x, 0)) >= two96, $"overflow {x}");
                continue;
            }
            FullDecimal back = r;
            int rs = back.Scale;
            Assert.IsTrue(rs <= 28 && rs <= Math.Max(scale, 0));
            if (scale >= 0 && scale <= 28 && FullInt.Abs(x.Mantissa) < (FullInt.One << 96))
            {
                Assert.AreEqual(Show(x), Show(back), $"exact {x}");
                continue;
            }
            // rounded half to even at its scale, the largest scale that fits
            Assert.AreEqual(Show(FullDecimal.Round(x, rs)), Show(back), $"rounded {x}");
            if (rs < Math.Min(28, Math.Max(scale, 0)))
            {
                FullDecimal finer = FullDecimal.Abs(FullDecimal.Round(x, rs + 1));
                Assert.IsTrue(FullInt.Abs(finer.Mantissa) >= (FullInt.One << 96), $"not the largest scale: {x} -> {r}");
            }
        }
        Assert.AreEqual(0.0000000000000000000000000000m, (decimal)P("1e-40"));
        Assert.AreEqual(28, ((FullDecimal)(decimal)P("1e-40")).Scale);
        Assert.AreEqual(decimal.MaxValue, (decimal)P("79228162514264337593543950335"));
        Assert.AreEqual(decimal.MaxValue, (decimal)P("79228162514264337593543950335.4"));
        Assert.ThrowsException<OverflowException>(() => (decimal)P("79228162514264337593543950335.5"));
        Assert.ThrowsException<OverflowException>(() => (decimal)P("1E+29"));
        Assert.AreEqual(1000m, (decimal)P("1E+3"));
        Assert.AreEqual("1000", ((decimal)P("1E+3")).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual(0.3333333333333333333333333333m, (decimal)P("0.33333333333333333333333333333333333"));
    }

    private static decimal RandomDecimal(Random rnd)
    {
        int lo = rnd.Next(int.MinValue, int.MaxValue), mid = rnd.Next(int.MinValue, int.MaxValue), hi = rnd.Next(int.MinValue, int.MaxValue);
        int kind = rnd.Next(3);
        if (kind == 0) { hi = 0; mid = 0; }
        else if (kind == 1) hi = 0;
        return new decimal(lo, mid, hi, rnd.Next(2) == 1, (byte)rnd.Next(0, 29));
    }

    [TestMethod]
    public void AgainstDecimal()
    {
        var rnd = new Random(6226);
        for (int i = 0; i < 100000; i++)
        {
            decimal d = RandomDecimal(rnd), e = RandomDecimal(rnd);
            FullDecimal x = d, y = e;
            Assert.AreEqual((FullDecimal)decimal.Truncate(d), FullDecimal.Truncate(x), $"Truncate {d}");
            Assert.AreEqual((FullDecimal)decimal.Floor(d), FullDecimal.Floor(x), $"Floor {d}");
            Assert.AreEqual((FullDecimal)decimal.Ceiling(d), FullDecimal.Ceiling(x), $"Ceiling {d}");
            Assert.AreEqual(0, FullDecimal.Truncate(x).Scale);
            int dec = rnd.Next(0, 29);
            Assert.AreEqual((FullDecimal)decimal.Round(d, dec, MidpointRounding.ToEven), FullDecimal.Round(x, dec), $"Round {d} {dec}");
            Assert.AreEqual((FullDecimal)decimal.Round(d, dec, MidpointRounding.AwayFromZero), FullDecimal.Round(x, dec, MidpointRounding.AwayFromZero), $"RoundAway {d} {dec}");
            Assert.AreEqual(d, (decimal)x, "decimal round trip");
            if (e != 0)
            {
#if NET
                // decimal's % rounds when its intermediate overflows (the scale drops): only the exact
                // ones; not on .NET Framework, whose decimal % is wrong in the last digits at times
                // (-15.896300279140308679 % -7.6252208819143736996932658245 ends in ...515, not ...510)
                decimal dr = d % e;
                if (((decimal.GetBits(dr)[3] >> 16) & 0xFF) == Math.Max(x.Scale, y.Scale)) Assert.AreEqual((FullDecimal)dr, x % y, $"{d} % {e}");
#endif
                var (q, r) = FullDecimal.DivRem(x, y);
                Assert.AreEqual(x, q * y + r, $"DivRem {d} {e}");
                Assert.IsTrue(FullDecimal.Abs(r) < FullDecimal.Abs(y) && (r.IsZero || r.IsNegative == x.IsNegative));
            }
            if (Math.Abs(d) < long.MaxValue) Assert.AreEqual((long)d, (long)x, $"(long) {d}");
            else if (Math.Abs(d) >= 9223372036854775809m) Assert.ThrowsException<OverflowException>(() => (long)x);
            if (Math.Abs(d) < int.MaxValue) Assert.AreEqual((int)d, (int)x, $"(int) {d}");
            Assert.AreEqual(FullInt.Parse(decimal.Truncate(d).ToString(CultureInfo.InvariantCulture)), (FullInt)x);
        }
        Assert.AreEqual(-1L, (long)P("-1.99"));
        Assert.AreEqual(1000L, (long)P("1E+3"));
        Assert.AreEqual(0, (int)P("0.999"));
        Assert.AreEqual(0, (int)P("9e-1073741760"));
        Assert.ThrowsException<OverflowException>(() => (byte)P("256.5"));
        Assert.AreEqual((byte)255, (byte)P("255.9"));
        Assert.AreEqual("1.2E+3", FullDecimal.Round(P("1234"), -2).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("12e2", Show(FullDecimal.Round(P("1234"), -2)));
        Assert.AreEqual("1.50", FullDecimal.Round(P("1.5"), 2).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("1e1", Show(FullDecimal.RoundToPrecision(P("9.99"), 1)));
        Assert.AreEqual("10e0", Show(FullDecimal.RoundToPrecision(P("9.99"), 2)));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.RoundToPrecision(P("1.5"), 0));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Round(P("1.5"), 0, (RoundingMode)7));
        Assert.ThrowsException<OverflowException>(() => FullDecimal.Round(P("1.5"), FullDecimal.MaxScale + 1));
        Assert.ThrowsException<DivideByZeroException>(() => P("1") % 0);
        // far scales: quotient zero, remainder a at the larger scale; no 10^k of the far one built
        Assert.AreEqual("1e-1073741760", Show(P("1e-1073741760") % 3));
        Assert.AreEqual("0e0", Show(FullDecimal.Round(P("1e-1073741760"), 0)));
        Assert.AreEqual("1e0", Show(FullDecimal.Ceiling(P("1e-1073741760"))));
        Assert.AreEqual("-1e0", Show(FullDecimal.Floor(P("-1e-1073741760"))));
    }
}
