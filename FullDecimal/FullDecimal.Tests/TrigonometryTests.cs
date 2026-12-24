using System.Globalization;

namespace FullNumerics.DecimalTests;

/// <summary>
/// Stages 9c and 9d beyond the vectors: the exact cases, the errors, tiny and huge arguments,
/// identities, and results independent of the cached π and of threads.
/// </summary>
[TestClass]
public class TrigonometryTests
{
    // stage 11: π by the Chudnovsky series and binary splitting against the former Machin-like
    // series, both within 2 units of π·2^bits, so they differ by at most 4 (sizes across the
    // multiplication thresholds)
    [TestMethod]
    public void PiChudnovskyAgreesWithMachin()
    {
        foreach (long bits in new long[] { 1, 2, 3, 10, 64, 100, 512, 1000, 4096, 10000, 33219, 65536, 100003 })
        {
            FullInt d = FullDecimal.ChudnovskyPiFixed(bits) - FullDecimal.MachinPiFixed(bits);
            Assert.IsTrue(FullInt.Abs(d) <= 4, $"bits {bits}: {d}");
        }
        // a long π rounded down to a shorter one: the same as the shorter one (two cache sizes)
        Assert.AreEqual(FullDecimal.Pi(5000), FullDecimal.RoundToPrecision(FullDecimal.Pi(20000), 5000, RoundingMode.HalfEven));
    }

    private static FullDecimal D(string s) => FullDecimal.Parse(s, CultureInfo.InvariantCulture);

    private static string S(FullDecimal x) => x.ToString(CultureInfo.InvariantCulture);

    [TestMethod]
    public void ConstantsAndExactCases()
    {
        Assert.AreEqual("3.141592653589793238", S(FullDecimal.Pi(19)));
        Assert.AreEqual("3", S(FullDecimal.Pi(1)));
        Assert.AreEqual("3.141592653589793238462643383279", S(FullDecimal.Pi(31, RoundingMode.Down)));
        Assert.AreEqual("2.718281828459045235", S(FullDecimal.E(19)));
        Assert.AreEqual("0", S(FullDecimal.Sin(D("0.000"))));
        Assert.AreEqual("1", S(FullDecimal.Cos(D("0.00"))));
        Assert.AreEqual("0", S(FullDecimal.Acos(1)));
        Assert.AreEqual("0", S(FullDecimal.Acosh(D("1.0"))));
        Assert.AreEqual("0", S(FullDecimal.Atan2(0, 5)));
        Assert.AreEqual("3.141592653589793238", S(FullDecimal.Atan2(0, -5)));
        Assert.AreEqual("-1.570796326794896619", S(FullDecimal.Atan2(-2, 0)));
        Assert.AreEqual("1.570796326794896619", S(FullDecimal.Acos(0)));
        Assert.AreEqual("-1.570796326794896619", S(FullDecimal.Asin(-1)));
        Assert.AreEqual("3.141592653589793238", S(FullDecimal.Acos(-1)));
        Assert.AreEqual("0.8414709848078965067", S(FullDecimal.Sin(1)));
        Assert.AreEqual("0.7853981633974483096", S(FullDecimal.Atan(1)));
    }

    [TestMethod]
    public void Errors()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Asin(D("1.0000001")));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Acos(-2));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Acosh(D("0.5")));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Atanh(1));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Atanh(D("-1.00")));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Sin(1, 0));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullDecimal.Pi(0));
        Assert.ThrowsException<OverflowException>(() => FullDecimal.Sinh(new FullDecimal(1, -10)));
        Assert.ThrowsException<OverflowException>(() => FullDecimal.Cosh(new FullDecimal(-3, -9)));
    }

    [TestMethod]
    public void TinyAndHugeArguments()
    {
        var t = new FullDecimal(1, 1000);
        Assert.AreEqual("1.0000E-1000", S(FullDecimal.Sin(t, 5)));
        Assert.AreEqual("9.9999E-1001", S(FullDecimal.Sin(t, 5, RoundingMode.Down)));
        Assert.AreEqual("1.0001E-1000", S(FullDecimal.Tan(t, 5, RoundingMode.Up)));
        Assert.AreEqual("-1.0001E-1000", S(FullDecimal.Asin(-t, 5, RoundingMode.Floor)));
        Assert.AreEqual("0.99999", S(FullDecimal.Cos(t, 5, RoundingMode.Down)));
        Assert.AreEqual("1.0000", S(FullDecimal.Cosh(t, 5, RoundingMode.Down)));
        Assert.AreEqual("1.0001", S(FullDecimal.Cosh(t, 5, RoundingMode.Ceiling)));
        Assert.AreEqual("1.000000000000000000", S(FullDecimal.Tanh(1000)));
        Assert.AreEqual("0.9999999999999999999", S(FullDecimal.Tanh(1000, 19, RoundingMode.Down)));
        Assert.AreEqual("-1.000000000000000000", S(FullDecimal.Tanh(-1000, 19, RoundingMode.Floor)));
        Assert.AreEqual("-0.9999999999999999999", S(FullDecimal.Tanh(-1000, 19, RoundingMode.Ceiling)));
        // a huge argument reduces with π to as many digits as it needs
        Assert.AreEqual(19L, FullDecimal.Sin(new FullDecimal(1, -100)).Precision);
        Assert.AreEqual("-0.8522008497671888018", S(FullDecimal.Sin(new FullDecimal(1, -22))));
        Assert.AreEqual("69.77069997038131583", S(FullDecimal.Asinh(new FullDecimal(1, -30))));
        Assert.AreEqual("69.77069997038131583", S(FullDecimal.Acosh(new FullDecimal(1, -30))));
    }

    [TestMethod]
    public void Identities()
    {
        var rnd = new Random(9201);
        var one = FullDecimal.One;
        for (int i = 0; i < 200; i++)
        {
            var x = new FullDecimal(rnd.Next(-3_000_000, 3_000_000), rnd.Next(0, 7));
            var s = FullDecimal.Sin(x, 40);
            var c = FullDecimal.Cos(x, 40);
            Assert.AreEqual(one, FullDecimal.RoundToPrecision(s * s + c * c, 30), $"sin²+cos² {x}");
            if (FullDecimal.Abs(x) < D("1.5"))
                Assert.AreEqual(FullDecimal.RoundToPrecision(x, 25), FullDecimal.RoundToPrecision(FullDecimal.Atan(FullDecimal.Tan(x, 50), 40), 25), $"atan(tan {x})");
            if (FullDecimal.Abs(x) < 50)
                Assert.AreEqual(FullDecimal.RoundToPrecision(x, 25), FullDecimal.RoundToPrecision(FullDecimal.Asinh(FullDecimal.Sinh(x, 60), 40), 25), $"asinh(sinh {x})");
        }
    }

    [TestMethod]
    public void IndependentOfCacheAndThreads()
    {
        var values = new[] { D("0.5"), D("-2.25"), D("12345.678"), D("1E-20"), D("0.999999") };
        string Run() => string.Join(";", values.Select(v =>
            S(FullDecimal.Sin(v, 25, RoundingMode.Up)) + "," + S(FullDecimal.Atan(v, 30)) + "," + S(FullDecimal.Tanh(v, 21, RoundingMode.Floor)) + "," +
            S(FullDecimal.Asin(FullDecimal.Abs(v) < 1 ? v : 1 / v, 22))));
        string before = Run();
        FullDecimal.Pi(3000);                                      // grows the cached π
        Assert.AreEqual(before, Run());
        var results = new string[8];
        Parallel.For(0, results.Length, i => results[i] = Run());
        foreach (var r in results) Assert.AreEqual(before, r);
    }
}
