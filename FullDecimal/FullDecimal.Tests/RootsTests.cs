using System.Globalization;

namespace FullNumerics.DecimalTests;

/// <summary>
/// Stage 9a beyond the vectors: the properties of the default path (an exact root is exact, so
/// Sqrt(x * x) == x), the errors, and the integer power against repeated multiplication.
/// </summary>
[TestClass]
public class RootsTests
{
    private static FullDecimal D(string s) => FullDecimal.Parse(s, CultureInfo.InvariantCulture);

    private static FullDecimal Random(Random rnd, int maxDigits)
    {
        int digits = rnd.Next(1, maxDigits + 1);
        var chars = new char[digits];
        chars[0] = (char)('1' + rnd.Next(9));
        for (int i = 1; i < digits; i++) chars[i] = (char)('0' + rnd.Next(10));
        var m = FullInt.Parse(new string(chars), CultureInfo.InvariantCulture);
        return new FullDecimal(rnd.Next(2) == 0 ? m : -m, rnd.Next(-20, 60));
    }

    [TestMethod]
    public void ExactRoots_AreExact_AnyLength()
    {
        var rnd = new Random(9001);
        for (int i = 0; i < 3000; i++)
        {
            var x = Random(rnd, i < 2000 ? 25 : 120);
            var a = FullDecimal.Abs(x);
            Assert.AreEqual(a, FullDecimal.Sqrt(x * x), "Sqrt(x*x) " + x.ToString(CultureInfo.InvariantCulture));
            Assert.AreEqual(x, FullDecimal.Cbrt(x * x * x), "Cbrt(x^3) " + x.ToString(CultureInfo.InvariantCulture));
            Assert.AreEqual(a, FullDecimal.RootN(FullDecimal.Pow(x, 4), 4), "RootN(x^4, 4)");
            Assert.AreEqual(x, FullDecimal.RootN(x, 1), "RootN(x, 1)");
        }
    }

    [TestMethod]
    public void DefaultPath_Examples()
    {
        // 19 digits, half to even; the ideal scale ceil(scale / n) when the root is exact
        Assert.AreEqual("1.414213562373095049", FullDecimal.Sqrt(2).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("1.259921049894873165", FullDecimal.Cbrt(2).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("-2", FullDecimal.Cbrt(-8).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("1.5", FullDecimal.Sqrt(D("2.25")).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("1.50", FullDecimal.Sqrt(D("2.2500")).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0.3", FullDecimal.Sqrt(D("0.09")).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0.000", FullDecimal.Sqrt(D("0.00000")).ToString(CultureInfo.InvariantCulture));
        // integer digits are never rounded away (A1): 20 integer digits
        var big = FullDecimal.Sqrt(D("123456789012345678901234567890123456789"));
        Assert.AreEqual(0, big.Scale);
        Assert.AreEqual(20L, big.Precision);
        // the integer power: exact, 1 / x^n by the default division
        Assert.AreEqual("2.2500", FullDecimal.Pow(D("1.50"), 2).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("1", FullDecimal.Pow(D("1.50"), 0).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0.25", FullDecimal.Pow(2, -2).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0.3333333333333333333", FullDecimal.Pow(3, -1).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0.33", FullDecimal.Pow(3, -1, 2).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual("0.34", FullDecimal.Pow(3, -1, 2, RoundingMode.Ceiling).ToString(CultureInfo.InvariantCulture));
    }

    [TestMethod]
    public void Pow_AsRepeatedMultiplication()
    {
        var rnd = new Random(9002);
        for (int i = 0; i < 400; i++)
        {
            var x = Random(rnd, 12);
            int n = rnd.Next(0, 25);
            FullDecimal p = FullDecimal.One;
            for (int k = 0; k < n; k++) p *= x;
            var got = FullDecimal.Pow(x, n);
            Assert.AreEqual(p.ToString(CultureInfo.InvariantCulture), got.ToString(CultureInfo.InvariantCulture), $"{x}^{n}");
            if (n > 0) Assert.AreEqual(FullDecimal.Divide(1, p), FullDecimal.Pow(x, -n), $"{x}^-{n}");
        }
    }

    [TestMethod]
    public void Errors()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Sqrt(-1));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Sqrt(D("-0.01"), 5));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.RootN(-16, 4));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.RootN(16, 0));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.RootN(16, -2, 5));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Sqrt(2, 0));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Sqrt(2, 5, (RoundingMode)99));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Pow(2, 3, 0));
        Assert.ThrowsException<DivideByZeroException>(() => FullDecimal.Pow(FullDecimal.Zero, -1));
        Assert.ThrowsException<DivideByZeroException>(() => FullDecimal.Pow(D("0.00"), -3, 5));
        // the resource rule and the scale range
        Assert.ThrowsException<OverflowException>(() => FullDecimal.Pow(2, int.MaxValue));
        Assert.ThrowsException<OverflowException>(() => FullDecimal.Pow(D("0.5"), int.MaxValue / 2 + 1));
        Assert.ThrowsException<OverflowException>(() => FullDecimal.Sqrt(2, 1_000_000_001));
        // ±1 to any power costs nothing
        Assert.AreEqual(FullDecimal.MinusOne, FullDecimal.Pow(-1, int.MaxValue));
        Assert.AreEqual(FullDecimal.One, FullDecimal.Pow(1, int.MinValue));
        // zero: zero at the ideal scale; zero to the power 0 is 1
        Assert.AreEqual(3, FullDecimal.Sqrt(D("0.00000"), 7).Scale);
        Assert.AreEqual(-2, FullDecimal.Cbrt(new FullDecimal(0, -7)).Scale);
        Assert.AreEqual(FullDecimal.One, FullDecimal.Pow(FullDecimal.Zero, 0));
    }

    [TestMethod]
    public void Extremes_NoHugePowerOfTen()
    {
        // tiny and huge values: the root's exponent moves, the work stays small
        var tiny = new FullDecimal(2, FullDecimal.MaxScale);
        var r = FullDecimal.Sqrt(tiny);
        Assert.AreEqual(19L, r.Precision);
        Assert.AreEqual(FullDecimal.MaxScale / 2 + 18, r.Scale);
        var huge = new FullDecimal(9, -(FullDecimal.MaxScale - 2));   // 9E+(2^30 − 66): an even exponent
        Assert.AreEqual("3E+536870879", FullDecimal.Sqrt(huge, 1).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual(new FullDecimal(3, -(FullDecimal.MaxScale - 2) / 2), FullDecimal.Sqrt(huge, 1));
        // the default path: the exact root first, not 536870880 integer digits
        Assert.AreEqual(new FullDecimal(3, -(FullDecimal.MaxScale - 2) / 2), FullDecimal.Sqrt(huge));
        Assert.AreEqual("1.0E+500", FullDecimal.Sqrt(new FullDecimal(100, -998)).ToString(CultureInfo.InvariantCulture));
        Assert.AreEqual(501L, FullDecimal.Sqrt(new FullDecimal(2, -1000)).Precision);   // inexact: all integer digits (A1)
        Assert.ThrowsException<OverflowException>(() => FullDecimal.Sqrt(new FullDecimal(2, -(FullDecimal.MaxScale - 2))));
    }
}
