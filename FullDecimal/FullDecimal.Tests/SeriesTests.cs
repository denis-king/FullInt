using System.Globalization;

namespace FullNumerics.DecimalTests;

/// <summary>
/// Stage 11b: the binary-splitting paths of the functions against the former series. Both give
/// correctly rounded results, so they must agree digit for digit, scale included, in every mode.
/// </summary>
[TestClass]
public class SeriesTests
{
    private static FullDecimal D(string s) => FullDecimal.Parse(s, CultureInfo.InvariantCulture);

    private static readonly string[] Arguments =
    {
        "1.2345678901234567890123", "-1.2345678901234567890123", "0.7", "-0.0001234", "100.5", "-57.25",
        "1E-30", "0.5", "2.302585092994045684017991454684", "-2.302585092994045684017991454684", "1", "-1",
        "0.6931471805599453094172321214581765680755", "123456.789",
    };

    private static readonly RoundingMode[] Modes = (RoundingMode[])Enum.GetValues(typeof(RoundingMode));

    [TestMethod]
    public void ExpBitBurstAgreesWithTaylor()
    {
        var rnd = new Random(1101);
        foreach (int digits in new[] { 30, 400, 2000, 4000 })
            foreach (string s in Arguments)
            {
                var x = D(s);
                var mode = Modes[rnd.Next(Modes.Length)];
                FullDecimal a = FullDecimal.ExpByPath(x, digits, mode, 0), b = FullDecimal.ExpByPath(x, digits, mode, 1);
                Assert.AreEqual(a.Mantissa, b.Mantissa, $"Exp({s}) to {digits} {mode}");
                Assert.AreEqual(a.Scale, b.Scale, $"Exp({s}) to {digits} {mode}");
            }
        // random arguments, both signs, up to 19 digits
        for (int i = 0; i < 60; i++)
        {
            var x = new FullDecimal((FullInt)rnd.Next() * rnd.Next() * (rnd.Next(2) == 0 ? 1 : -1), rnd.Next(16, 30));   // |x| below 5000
            int digits = rnd.Next(1, 3) == 1 ? rnd.Next(1, 200) : rnd.Next(1800, 3000);
            var mode = Modes[rnd.Next(Modes.Length)];
            FullDecimal a = FullDecimal.ExpByPath(x, digits, mode, 0), b = FullDecimal.ExpByPath(x, digits, mode, 1);
            Assert.AreEqual(a, b, $"Exp({x}) to {digits} {mode}");
            Assert.AreEqual(a.Scale, b.Scale);
        }
    }

    [TestMethod]
    public void LnNewtonAgreesWithSeries()
    {
        var rnd = new Random(1102);
        string[] args = { "1.2345678901234567890123", "0.7", "1.0001234", "0.9999", "100.5", "1E-30", "0.5", "2",
            "1.999", "123456.789", "1E+300", "2.718281828459045235360287471352662497757", "0.6931471805599453094172321214581765680755" };
        foreach (int digits in new[] { 30, 400, 2000, 4000 })
            foreach (string s in args)
            {
                var x = D(s);
                var mode = Modes[rnd.Next(Modes.Length)];
                FullDecimal a = FullDecimal.LogByPath(x, digits, mode, 0), b = FullDecimal.LogByPath(x, digits, mode, 1);
                Assert.AreEqual(a.Mantissa, b.Mantissa, $"Log({s}) to {digits} {mode}");
                Assert.AreEqual(a.Scale, b.Scale, $"Log({s}) to {digits} {mode}");
            }
        for (int i = 0; i < 60; i++)
        {
            var x = new FullDecimal((FullInt)rnd.Next(1, int.MaxValue) * rnd.Next(1, int.MaxValue), rnd.Next(0, 30));
            int digits = rnd.Next(1, 3) == 1 ? rnd.Next(1, 200) : rnd.Next(1800, 3000);
            var mode = Modes[rnd.Next(Modes.Length)];
            FullDecimal a = FullDecimal.LogByPath(x, digits, mode, 0), b = FullDecimal.LogByPath(x, digits, mode, 1);
            Assert.AreEqual(a, b, $"Log({x}) to {digits} {mode}");
            Assert.AreEqual(a.Scale, b.Scale);
        }
    }

    // the trigonometric functions by the series (path 1) and by the bit-burst paths (path 2)
    private static FullDecimal ByTrigPath(Func<FullDecimal> f, int path)
    {
        FullDecimal.t_trigPath = path;
        try { return f(); }
        finally { FullDecimal.t_trigPath = 0; }
    }

    [TestMethod]
    public void TrigBitBurstAgreesWithSeries()
    {
        var rnd = new Random(1103);
        string[] args = { "1.2345678901234567890123", "-0.7", "0.0001234", "1E-30", "0.5", "-1", "0.999", "3.14159",
            "-1.5707963267948966192313216916397514420985", "100.5", "-57.25", "123456.789", "0.7853981633974483096156608458198757210493" };
        var fns = new (string Name, Func<FullDecimal, int, RoundingMode, FullDecimal> F, bool Unit)[]
        {
            ("Sin", FullDecimal.Sin, false), ("Cos", FullDecimal.Cos, false), ("Tan", FullDecimal.Tan, false),
            ("Atan", FullDecimal.Atan, false), ("Asin", FullDecimal.Asin, true), ("Acos", FullDecimal.Acos, true),
            ("Atan2", (x, d, m) => FullDecimal.Atan2(x, D("-0.3"), d, m), false),
        };
        foreach (int digits in new[] { 30, 400, 2000 })
            foreach (var fn in fns)
                foreach (string s in args)
                {
                    var x = D(s);
                    if (fn.Unit && FullDecimal.Abs(x) > FullDecimal.One) continue;
                    var mode = Modes[rnd.Next(Modes.Length)];
                    FullDecimal a = ByTrigPath(() => fn.F(x, digits, mode), 1), b = ByTrigPath(() => fn.F(x, digits, mode), 2);
                    Assert.AreEqual(a.Mantissa, b.Mantissa, $"{fn.Name}({s}) to {digits} {mode}");
                    Assert.AreEqual(a.Scale, b.Scale, $"{fn.Name}({s}) to {digits} {mode}");
                }
        for (int i = 0; i < 40; i++)
        {
            var x = new FullDecimal((FullInt)rnd.Next() * rnd.Next() * (rnd.Next(2) == 0 ? 1 : -1), rnd.Next(10, 30));
            int digits = rnd.Next(1, 3) == 1 ? rnd.Next(1, 200) : rnd.Next(1800, 2600);
            var fn = fns[rnd.Next(4)];
            var mode = Modes[rnd.Next(Modes.Length)];
            FullDecimal a = ByTrigPath(() => fn.F(x, digits, mode), 1), b = ByTrigPath(() => fn.F(x, digits, mode), 2);
            Assert.AreEqual(a, b, $"{fn.Name}({x}) to {digits} {mode}");
            Assert.AreEqual(a.Scale, b.Scale);
        }
    }

    // stage 11c: the division and the square root by two guard digits against the remainder paths,
    // long operands, exact results and ties (the guard digits 00 and 50) included
    private static void Both(string name, Func<FullDecimal> f, string what)
    {
        FullDecimal.t_guardOff = true;
        FullDecimal a;
        try { a = f(); }
        finally { FullDecimal.t_guardOff = false; }
        FullDecimal b = f();
        Assert.AreEqual(a.Mantissa, b.Mantissa, $"{name} {what}");
        Assert.AreEqual(a.Scale, b.Scale, $"{name} {what}");
    }

    [TestMethod]
    public void GuardDigitsAgreeWithRemainder()
    {
        var rnd = new Random(1105);
        string Digits(int n)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append((char)('1' + rnd.Next(9)));
            for (int i = 1; i < n; i++) sb.Append((char)('0' + rnd.Next(10)));
            return sb.ToString();
        }
        for (int i = 0; i < 50; i++)
        {
            int digits = rnd.Next(600, 2100);
            var mode = Modes[rnd.Next(Modes.Length)];
            var a = D(Digits(rnd.Next(10, 2000)) + "E-" + rnd.Next(900));
            var b = D(Digits(rnd.Next(1, 1500)) + "E-" + rnd.Next(900));
            string what = $"{i} to {digits} {mode}";
            Both("div", () => FullDecimal.Divide(a, b, digits, mode), what);
            Both("div/exact", () => FullDecimal.Divide(a * b, b, digits, mode), what);
            Both("sqrt", () => FullDecimal.Sqrt(a, digits, mode), what);
            Both("sqrt/exact", () => FullDecimal.Sqrt(a * a, digits, mode), what);
            var h = D(Digits(digits) + "5E-" + digits);
            Both("sqrt/tie", () => FullDecimal.Sqrt(h * h, digits, mode), what);
            var c = D(Digits(digits) + "5");
            var b2 = D(Digits(rnd.Next(5, 300)));
            Both("div/tie", () => FullDecimal.Divide(c * b2, b2, digits, mode), what);
        }
    }
}
