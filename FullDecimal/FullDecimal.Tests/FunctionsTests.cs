using System.Globalization;

namespace FullNumerics.DecimalTests;

/// <summary>
/// Stage 9b beyond the vectors: the exact cases and their scales, the errors, extreme arguments, and
/// that results do not depend on the state of the cached constants or on threads.
/// </summary>
[TestClass]
public class FunctionsTests
{
    private static FullDecimal D(string s) => FullDecimal.Parse(s, CultureInfo.InvariantCulture);

    private static string S(FullDecimal x) => x.ToString(CultureInfo.InvariantCulture);

    [TestMethod]
    public void ExactCases()
    {
        Assert.AreEqual("1", S(FullDecimal.Exp(D("0.000"))));
        Assert.AreEqual("0", S(FullDecimal.Log(D("1.000"))));
        Assert.AreEqual("3", S(FullDecimal.Log10(1000)));
        Assert.AreEqual("-3", S(FullDecimal.Log10(D("0.001"))));
        Assert.AreEqual("3E+2", S(FullDecimal.Log10(new FullDecimal(1, -300), 1)));
        Assert.AreEqual("-3", S(FullDecimal.Log2(D("0.125"))));
        Assert.AreEqual("10", S(FullDecimal.Log2(1024)));
        Assert.AreEqual("1.5", S(FullDecimal.Log(8, 4)));
        Assert.AreEqual("0", S(FullDecimal.Log(1, 7)));
        Assert.AreEqual("-0.5", S(FullDecimal.Log(D("0.5"), 4)));
        // exact powers: the ideal scale ceil(y · scale), as the roots
        Assert.AreEqual("2", S(FullDecimal.Pow(4, D("0.5"))));
        Assert.AreEqual(FullDecimal.Sqrt(D("4.00")).ToString(CultureInfo.InvariantCulture), S(FullDecimal.Pow(D("4.00"), D("0.5"))));
        Assert.AreEqual("8", S(FullDecimal.Pow(4, D("1.5"))));
        Assert.AreEqual("0.1", S(FullDecimal.Pow(100, D("-0.5"))));
        Assert.AreEqual("2", S(FullDecimal.Pow(1024, D("0.1"))));
        Assert.AreEqual("16", S(FullDecimal.Pow(4, D("2.0"))));        // integral: the integer power
        Assert.AreEqual("0.00", S(FullDecimal.Pow(D("0.000"), D("0.5"))));
        Assert.AreEqual("1", S(FullDecimal.Pow(D("123.45"), FullDecimal.Zero)));
        // inexact: 19 digits by default, strict
        Assert.AreEqual("1.414213562373095049", S(FullDecimal.Pow(2, D("0.5"))));
        Assert.AreEqual("2.718281828459045235", S(FullDecimal.Exp(1)));
        Assert.AreEqual("0.6931471805599453094", S(FullDecimal.Log(2)));
        Assert.AreEqual("2.688117141816135448E+43", S(FullDecimal.Exp(100)));
    }

    [TestMethod]
    public void Errors()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Log(0));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Log(-1));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Log10(D("-0.5")));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Log2(0, 5));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Log(5, 1));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Log(5, D("1.000")));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Log(5, 0));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Log(5, -2));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Pow(-8, D("0.5")));
        Assert.ThrowsException<DivideByZeroException>(() => FullDecimal.Pow(0, D("-0.5")));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Exp(1, 0));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Exp(1, 5, (RoundingMode)9));
        Assert.ThrowsException<OverflowException>(() => FullDecimal.Exp(new FullDecimal(1, -10)));
        Assert.ThrowsException<OverflowException>(() => FullDecimal.Exp(3_000_000_000L));
        Assert.ThrowsException<OverflowException>(() => FullDecimal.Exp(-3_000_000_000L));
        Assert.ThrowsException<OverflowException>(() => FullDecimal.Pow(10, D("1e12")));
        Assert.ThrowsException<OverflowException>(() => FullDecimal.Exp(1, 500_000_001));
    }

    [TestMethod]
    public void Extremes()
    {
        // e^x near the ends of the scale range, tiny arguments, logarithms of huge and tiny values
        var big = FullDecimal.Exp(2_000_000_000L);
        Assert.AreEqual(19L, big.Precision);
        Assert.AreEqual(-868588945, big.Scale);
        Assert.AreEqual("1.0000", S(FullDecimal.Exp(new FullDecimal(1, 1000), 5)));
        Assert.AreEqual("1.0001", S(FullDecimal.Exp(new FullDecimal(1, 1000), 5, RoundingMode.Up)));
        Assert.AreEqual("0.99999", S(FullDecimal.Exp(new FullDecimal(-1, 1000), 5, RoundingMode.Down)));
        Assert.AreEqual("1.0000", S(FullDecimal.Exp(new FullDecimal(-1, 1000), 5)));
        Assert.AreEqual("2302585092.994045684", S(FullDecimal.Log(new FullDecimal(1, -1_000_000_000))));
        Assert.AreEqual("-2472381770.301190282", S(FullDecimal.Log(new FullDecimal(1, FullDecimal.MaxScale))));
        // ln(1 + 10^-1000): the value 10^-1000 − 10^-2000/2 …, rounded with the relative precision
        var x = FullDecimal.One + new FullDecimal(1, 1000);
        Assert.AreEqual("1.000000000000000000E-1000", S(FullDecimal.Log(x)));
        Assert.AreEqual("9.999999999999999999E-1001", S(FullDecimal.Log(x, 19, RoundingMode.Down)));
    }

    [TestMethod]
    public void IndependentOfCacheAndThreads()
    {
        var values = new[] { D("2"), D("0.5"), D("123.456"), D("1.0000001"), D("-7.25"), D("98765432109876543210") };
        string Run() => string.Join(";", values.Select(v => (v.Precision - v.Scale < 6 ? S(FullDecimal.Exp(v, 25, RoundingMode.Up)) : "") + "," +
            (v.Sign > 0 ? S(FullDecimal.Log(v, 25, RoundingMode.Down)) + "," + S(FullDecimal.Log2(v, 30)) + "," + S(FullDecimal.Pow(v, D("0.37"), 21)) : "")));
        string before = Run();
        FullDecimal.Log(3, 2000, RoundingMode.HalfEven);          // grows the cached ln2 / ln10
        Assert.AreEqual(before, Run());
        var results = new string[8];
        Parallel.For(0, results.Length, i => results[i] = Run());
        foreach (var r in results) Assert.AreEqual(before, r);
    }

    [TestMethod]
    public void Identities()
    {
        // Log(Exp(x)) and Exp(Log(x)) come back within the last digit; Log10 / Log2 against Log(x, base)
        var rnd = new Random(9101);
        for (int i = 0; i < 300; i++)
        {
            var x = new FullDecimal(rnd.Next(1, 1_000_000), rnd.Next(0, 6));
            var back = FullDecimal.Log(FullDecimal.Exp(x, 40), 30, RoundingMode.HalfEven);
            Assert.IsTrue(FullDecimal.Abs(back - x) <= new FullDecimal(1, 30 - 1 - (int)(x.Precision - 1 - x.Scale) - 1), $"log(exp({x}))");
            var y = FullDecimal.Exp(FullDecimal.Log(x, 40, RoundingMode.HalfEven), 30);
            Assert.AreEqual(FullDecimal.RoundToPrecision(x, 25), FullDecimal.RoundToPrecision(y, 25), $"exp(log({x}))");
            Assert.AreEqual(FullDecimal.Log10(x, 20), FullDecimal.Log(x, 10, 20, RoundingMode.HalfEven), $"log10({x})");
            Assert.AreEqual(FullDecimal.Log2(x, 20), FullDecimal.Log(x, 2, 20, RoundingMode.HalfEven), $"log2({x})");
        }
    }
}
