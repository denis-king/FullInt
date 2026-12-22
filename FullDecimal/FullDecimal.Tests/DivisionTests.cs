using System.Globalization;

namespace FullNumerics.DecimalTests;

/// <summary>
/// Stage 7 properties: x / 1 == x and x / 1.0 == x on the default path (A1); the default path
/// against the explicit one; the rounded Add / Subtract / Multiply against the exact result rounded,
/// also across far scales; the resource rule.
/// </summary>
[TestClass]
public class DivisionTests
{
    private static string Show(FullDecimal x) => VectorTests.Show(x);
    private static FullDecimal P(string s) => FullDecimal.Parse(s, CultureInfo.InvariantCulture);

    private static FullDecimal RandomValue(Random rnd, int maxDigits, int minScale, int maxScale)
    {
        int digits = rnd.Next(1, maxDigits + 1);
        var sb = new System.Text.StringBuilder();
        sb.Append((char)('1' + rnd.Next(9)));
        for (int j = 1; j < digits; j++) sb.Append((char)('0' + rnd.Next(10)));
        var x = new FullDecimal(FullInt.Parse(sb.ToString()), rnd.Next(minScale, maxScale + 1));
        return rnd.Next(2) == 0 ? -x : x;
    }

    [TestMethod]
    public void DivideByOneKeepsTheValue()
    {
        var rnd = new Random(7);
        FullDecimal one = 1, oneZero = P("1.0"), oneLong = P("1.000000000000000000000000000000");
        for (int i = 0; i < 20000; i++)
        {
            FullDecimal x = RandomValue(rnd, 60, -5, 0);   // integers (scale ≤ 0) of any length
            x = FullDecimal.Round(x, 0);
            Assert.AreEqual(x, x / one, $"{x} / 1");
            Assert.AreEqual(x, x / oneZero, $"{x} / 1.0");
            Assert.AreEqual(x, x / oneLong, $"{x} / 1.000…");
            Assert.AreEqual(Show(x), Show(x / one), $"{x} / 1 keeps the scale");
            FullDecimal y = RandomValue(rnd, 19, 0, 10);  // at most 19 digits: exact by 1 as well
            Assert.AreEqual(Show(y), Show(y / one), $"{y} / 1");
        }
    }

    [TestMethod]
    public void DefaultPathAgainstExplicit()
    {
        var rnd = new Random(77);
        for (int i = 0; i < 20000; i++)
        {
            FullDecimal a = RandomValue(rnd, 40, -10, 30), b = RandomValue(rnd, 40, -10, 30);
            FullDecimal q = a / b;
            Assert.AreEqual(Show(FullDecimal.DivideCore(in a, in b, 0, RoundingMode.HalfEven)), Show(q));
            // the default path rounds to max(19, integer digits) digits: the explicit path with
            // that many digits gives the same value (the explicit one may stop at another scale
            // only for an exact quotient)
            FullDecimal e = FullDecimal.Divide(a, b, (int)Math.Max(19, q.Precision));
            Assert.AreEqual(e, q, $"{a} / {b}");
            // a quotient rounded half to even within half a unit of the last digit
            FullDecimal err = FullDecimal.Abs(q * b - a);
            FullDecimal unit = new FullDecimal(1, q.Scale);
            Assert.IsTrue(err * 2 <= FullDecimal.Abs(b) * unit, $"error {a} / {b}");
        }
    }

    [TestMethod]
    public void RoundedArithmetic()
    {
        var rnd = new Random(777);
        RoundingMode[] modes = { RoundingMode.HalfEven, RoundingMode.HalfUp, RoundingMode.HalfDown, RoundingMode.Down, RoundingMode.Up, RoundingMode.Floor, RoundingMode.Ceiling };
        for (int i = 0; i < 30000; i++)
        {
            FullDecimal a = RandomValue(rnd, 30, -20, 30), b = RandomValue(rnd, 30, -20, 30);
            if (i % 3 == 0) b = RandomValue(rnd, 12, 200, 400);   // far below: the sticky substitution
            if (i % 7 == 0) a = new FullDecimal(FullInt.MultiplyByPow10(FullInt.One, rnd.Next(0, 30)), rnd.Next(-5, 5));   // powers of 10: borrows
            int digits = rnd.Next(1, 40);
            var mode = modes[rnd.Next(modes.Length)];
            Assert.AreEqual(Show(FullDecimal.RoundToPrecision(a + b, digits, mode)), Show(FullDecimal.Add(a, b, digits, mode)), $"Add {a} {b} {digits} {mode}");
            Assert.AreEqual(Show(FullDecimal.RoundToPrecision(a - b, digits, mode)), Show(FullDecimal.Subtract(a, b, digits, mode)), $"Subtract {a} {b} {digits} {mode}");
            Assert.AreEqual(Show(FullDecimal.RoundToPrecision(b - a, digits, mode)), Show(FullDecimal.Add(b, -a, digits, mode)), $"Add {b} {-a} {digits} {mode}");
            Assert.AreEqual(Show(FullDecimal.RoundToPrecision(a * b, digits, mode)), Show(FullDecimal.Multiply(a, b, digits, mode)), $"Multiply {a} {b}");
        }
        // far apart: no exact sum built
        Assert.AreEqual("1.000000000E+1000000", FullDecimal.Add(P("1E+1000000"), P("1E-1000000"), 10).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("1.000000001E+1000000", FullDecimal.Add(P("1E+1000000"), P("1E-1000000"), 10, RoundingMode.Up).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("9.999999999E+999999", FullDecimal.Subtract(P("1E+1000000"), P("1E-1000000"), 10, RoundingMode.Down).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("1E+1073741760", FullDecimal.Add(P("1E+1073741760"), P("1E-1073741760"), 1).ToString(CultureInfo.InvariantCulture));
    }

    [TestMethod]
    public void ResourceRule()
    {
        Assert.ThrowsException<OverflowException>(() => P("1E+1073741760") + 1);
        Assert.ThrowsException<OverflowException>(() => P("1E+1073741760") / 3);
        Assert.ThrowsException<OverflowException>(() => FullDecimal.Round(1, FullDecimal.MaxScale));
        Assert.ThrowsException<OverflowException>(() => (FullInt)P("1E+1000000000"));
        Assert.ThrowsException<OverflowException>(() => P("1E+1073741760") % 3);
        Assert.ThrowsException<OverflowException>(() => FullDecimal.Divide(1, 3, 1_000_000_001));
        // within the limit, and bounded alternatives stay cheap
        Assert.AreEqual("3.3E+1073741759", FullDecimal.Divide(P("1E+1073741760"), 3, 2).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual(0, P("1E+1073741760").CompareTo(P("10E+1073741759")));
        Assert.AreEqual(double.PositiveInfinity, (double)P("1E+1073741760"));
    }

    [TestMethod]
    public void Cases()
    {
        Assert.AreEqual("0.3333333333333333333", (P("1") / 3).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("2.5", (P("10") / 4).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0.5", (P("1.0") / 2).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("1.00", (P("1.00") / 1).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("3.0", (P("6.0") / 2).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("2", (P("2.0") / P("1.0")).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0E+2", (P("0") / P("0.01")).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("-0.6666666666666666667", (P("-2") / 3).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("3.3E+2", FullDecimal.Divide(1000, 3, 2).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("20e1", Show(FullDecimal.Divide(1000, 5, 2)));
        Assert.AreEqual("12345678901234567890123", (P("12345678901234567890123") / 1).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("4115226300411522630041", (P("12345678901234567890123") / 3).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0.3333", FullDecimal.Divide(1, 3, 4, RoundingMode.Down).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0.3334", FullDecimal.Divide(1, 3, 4, RoundingMode.Up).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("-0.3334", FullDecimal.Divide(-1, 3, 4, RoundingMode.Floor).ToString(CultureInfo.InvariantCulture));
        Assert.ThrowsException<DivideByZeroException>(() => P("1") / 0);
        Assert.ThrowsException<DivideByZeroException>(() => P("0") / P("0.0"));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Divide(1, 3, 0));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Add(1, 3, 0));
    }
}
