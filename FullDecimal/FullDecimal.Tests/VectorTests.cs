using System.Globalization;
using System.Text;

namespace FullNumerics.DecimalTests;

/// <summary>
/// The golden vectors of FullDecimal/vectors (design §7, §19.2), the operations of stage 4:
/// add, sub, mul, cmp. Every number token is also checked through both ways in (Parse and the
/// (FullInt, scale) constructor) and the text round trip; equal pairs of cmp also by the hash.
/// </summary>
[TestClass]
public class VectorTests
{
    internal static string VectorsDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "FullDecimal", "vectors");
            if (File.Exists(Path.Combine(candidate, "add.txt"))) return candidate;
            candidate = Path.Combine(dir.FullName, "vectors");
            if (File.Exists(Path.Combine(candidate, "add.txt"))) return candidate;
        }
        throw new InvalidOperationException("FullDecimal/vectors not found above " + AppContext.BaseDirectory);
    }

    // "<signed mantissa>e<exponent>", exponent = -scale
    internal static FullDecimal Num(string token)
    {
        int e = token.IndexOf('e');
        var m = FullInt.Parse(token.Substring(0, e), CultureInfo.InvariantCulture);
        int scale = checked(-int.Parse(token.Substring(e + 1), CultureInfo.InvariantCulture));
        return new FullDecimal(m, scale);
    }

    internal static string Show(FullDecimal x) =>
        x.Mantissa.ToString(CultureInfo.InvariantCulture) + "e" + (-(long)x.Scale).ToString(CultureInfo.InvariantCulture);

    private sealed class Report
    {
        public int Checks, Failures;
        private readonly StringBuilder _text = new();

        public void Expect(string what, string got, string expected, string line)
        {
            Checks++;
            if (got == expected) return;
            Failures++;
            if (Failures <= 20) _text.AppendLine($"{what}: {Short(line)}: got {Short(got)}");
        }

        public void Done(string name)
        {
            Console.WriteLine($"{name}: {Checks} checks, {Failures} failures");
            if (Failures > 0) Assert.Fail($"{name}: {Failures} of {Checks} failed\n{_text}");
        }

        private static string Short(string s) => s.Length <= 160 ? s : s.Substring(0, 160) + "...";
    }

    [TestMethod]
    public void Double() => RunFile("double", (p, line, r) =>
    {
        double d = BitConverter.Int64BitsToDouble(unchecked((long)ulong.Parse(p[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
        r.Expect("double", Show((FullDecimal)d), p[2], line);
        r.Expect("double/own", Show(FullDecimal.ShortestRoundTrip(d, single: false)), p[2], line);
    }, numbers: 0);

    [TestMethod]
    public void Bytes() => RunFile("bytes", (p, line, r) =>
    {
        var x = Num(p[1]);
        r.Expect("bytes", SerializationTests.Hex(x.ToByteArray()), p[2], line);
        r.Expect("bytes/read", Show(new FullDecimal(SerializationTests.FromHex(p[2]))), p[1], line);
    }, numbers: 1);

    private static void RunFile(string op, Action<string[], string, Report> check, int numbers = 2)
    {
        var report = new Report();
        foreach (string line in File.ReadLines(Path.Combine(VectorsDir(), op + ".txt")))
        {
            if (line.Length == 0 || line[0] == '#') continue;
            string[] f = line.Split(' ');
            if (f[0] != op) continue;
            for (int i = 1; i <= numbers; i++) CheckToken(f[i], line, report);
            string got;
            try { check(f, line, report); continue; }
            catch (OverflowException) { got = "!Overflow"; }
            catch (DivideByZeroException) { got = "!DivideByZero"; }
            report.Expect(op, got, f[f.Length - 1], line);
        }
        report.Done(op);
    }

    // both ways in agree; the text round trip keeps the mantissa and the scale
    private static void CheckToken(string token, string line, Report report)
    {
        var a = Num(token);
        report.Expect("Parse(token)", Show(FullDecimal.Parse(token, CultureInfo.InvariantCulture)), token, line);
        report.Expect("Parse(ToString)", Show(FullDecimal.Parse(a.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)), token, line);
    }

    private static void Binary(string op, Func<FullDecimal, FullDecimal, FullDecimal> f) =>
        RunFile(op, (p, line, r) => r.Expect(op, Show(f(Num(p[1]), Num(p[2]))), p[3], line));

    [TestMethod] public void Add() => Binary("add", (a, b) => a + b);
    [TestMethod] public void Sub() => Binary("sub", (a, b) => a - b);
    [TestMethod] public void Mul() => Binary("mul", (a, b) => a * b);

    [TestMethod]
    public void Cmp() => RunFile("cmp", (p, line, r) =>
    {
        var a = Num(p[1]);
        var b = Num(p[2]);
        int c = FullDecimal.Compare(a, b);
        r.Expect("cmp", c.ToString(CultureInfo.InvariantCulture), p[3], line);
        r.Expect("-cmp", (-FullDecimal.Compare(b, a)).ToString(CultureInfo.InvariantCulture), p[3], line);
        r.Expect("Equals", (a == b).ToString(CultureInfo.InvariantCulture), (p[3] == "0").ToString(CultureInfo.InvariantCulture), line);
        if (c == 0) r.Expect("hash", b.GetHashCode().ToString(CultureInfo.InvariantCulture), a.GetHashCode().ToString(CultureInfo.InvariantCulture), line);
    });

    internal static RoundingMode Mode(string name) => (RoundingMode)Enum.Parse(typeof(RoundingMode), name);

    // the MidpointRounding value of a mode, -1 for HalfDown (none)
    private static int Midpoint(RoundingMode m) => m switch
    {
        RoundingMode.HalfEven => 0, RoundingMode.HalfUp => 1, RoundingMode.Down => 2,
        RoundingMode.Floor => 3, RoundingMode.Ceiling => 4, _ => -1,
    };

    [TestMethod]
    public void Round() => RunFile("round", (p, line, r) =>
    {
        var x = Num(p[1]);
        int decimals = int.Parse(p[2], CultureInfo.InvariantCulture);
        var mode = Mode(p[3]);
        r.Expect("round", Show(FullDecimal.Round(x, decimals, mode)), p[4], line);
        int mp = Midpoint(mode);
        if (mp >= 0) r.Expect("round/MidpointRounding", Show(FullDecimal.Round(x, decimals, (MidpointRounding)mp)), p[4], line);
        if (mode == RoundingMode.HalfEven) r.Expect("round/default", Show(FullDecimal.Round(x, decimals)), p[4], line);
        if (decimals == 0)
        {
            if (mode == RoundingMode.HalfEven) r.Expect("Round(x)", Show(FullDecimal.Round(x)), p[4], line);
            if (mode == RoundingMode.Down) r.Expect("Truncate", Show(FullDecimal.Truncate(x)), p[4], line);
            if (mode == RoundingMode.Floor) r.Expect("Floor", Show(FullDecimal.Floor(x)), p[4], line);
            if (mode == RoundingMode.Ceiling) r.Expect("Ceiling", Show(FullDecimal.Ceiling(x)), p[4], line);
        }
    }, numbers: 1);

    [TestMethod]
    public void RoundToPrecision() => RunFile("roundsig", (p, line, r) =>
    {
        var x = Num(p[1]);
        int digits = int.Parse(p[2], CultureInfo.InvariantCulture);
        var mode = Mode(p[3]);
        r.Expect("roundsig", Show(FullDecimal.RoundToPrecision(x, digits, mode)), p[4], line);
        if (mode == RoundingMode.HalfEven) r.Expect("roundsig/default", Show(FullDecimal.RoundToPrecision(x, digits)), p[4], line);
    }, numbers: 1);

    [TestMethod]
    public void Rem() => RunFile("rem", (p, line, r) =>
    {
        var a = Num(p[1]);
        var b = Num(p[2]);
        string got;
        try { got = Show(a % b); } catch (DivideByZeroException) { got = "!DivideByZero"; }
        r.Expect("%", got, p[3], line);
        try { got = Show(FullDecimal.Remainder(a, b)); } catch (DivideByZeroException) { got = "!DivideByZero"; }
        r.Expect("Remainder", got, p[3], line);
    });

    [TestMethod]
    public void DivRem() => RunFile("divrem", (p, line, r) =>
    {
        var a = Num(p[1]);
        var b = Num(p[2]);
        string got;
        try { var (q, m) = FullDecimal.DivRem(a, b); got = Show(q) + " " + Show(m); }
        catch (DivideByZeroException) { got = "!DivideByZero"; }
        r.Expect("DivRem", got, p[3] == "!DivideByZero" ? p[3] : p[3] + " " + p[4], line);
    });

    [TestMethod]
    public void Div() => RunFile("div", (p, line, r) =>
    {
        var a = Num(p[1]);
        var b = Num(p[2]);
        string got;
        try { got = Show(a / b); } catch (DivideByZeroException) { got = "!DivideByZero"; }
        r.Expect("/", got, p[3], line);
        // the general path on the same case (the compact fast path is skipped)
        try { got = Show(FullDecimal.DivideCore(in a, in b, 0, RoundingMode.HalfEven)); } catch (DivideByZeroException) { got = "!DivideByZero"; }
        r.Expect("/ general", got, p[3], line);
    });

    [TestMethod]
    public void Divd() => RunFile("divd", (p, line, r) =>
    {
        var a = Num(p[1]);
        var b = Num(p[2]);
        int digits = int.Parse(p[3], CultureInfo.InvariantCulture);
        var mode = Mode(p[4]);
        string got;
        try { got = Show(FullDecimal.Divide(a, b, digits, mode)); } catch (DivideByZeroException) { got = "!DivideByZero"; }
        r.Expect("Divide(digits)", got, p[5], line);
        int mp = Midpoint(mode);
        if (mp >= 0 && p[5] != "!DivideByZero") r.Expect("Divide/MidpointRounding", Show(FullDecimal.Divide(a, b, digits, (MidpointRounding)mp)), p[5], line);
    });

    [TestMethod]
    public void Sqrt() => RunFile("sqrt", (p, line, r) =>
    {
        var x = Num(p[1]);
        int digits = int.Parse(p[2], CultureInfo.InvariantCulture);
        var mode = Mode(p[3]);
        r.Expect("Sqrt(digits)", Show(FullDecimal.Sqrt(x, digits, mode)), p[4], line);
        r.Expect("RootN(2, digits)", Show(FullDecimal.RootN(x, 2, digits, mode)), p[4], line);
        int mp = Midpoint(mode);
        if (mp >= 0) r.Expect("Sqrt/MidpointRounding", Show(FullDecimal.Sqrt(x, digits, (MidpointRounding)mp)), p[4], line);
        if (mode == RoundingMode.HalfEven) r.Expect("Sqrt/default mode", Show(FullDecimal.Sqrt(x, digits)), p[4], line);
    }, numbers: 1);

    [TestMethod]
    public void Root() => RunFile("root", (p, line, r) =>
    {
        var x = Num(p[1]);
        int n = int.Parse(p[2], CultureInfo.InvariantCulture);
        int digits = int.Parse(p[3], CultureInfo.InvariantCulture);
        var mode = Mode(p[4]);
        if (digits == 0)
        {
            r.Expect("RootN", Show(FullDecimal.RootN(x, n)), p[5], line);
            if (n == 2) r.Expect("Sqrt", Show(FullDecimal.Sqrt(x)), p[5], line);
            if (n == 3) r.Expect("Cbrt", Show(FullDecimal.Cbrt(x)), p[5], line);
            return;
        }
        r.Expect("RootN(digits)", Show(FullDecimal.RootN(x, n, digits, mode)), p[5], line);
        if (n == 2) r.Expect("Sqrt(digits)", Show(FullDecimal.Sqrt(x, digits, mode)), p[5], line);
        if (n == 3) r.Expect("Cbrt(digits)", Show(FullDecimal.Cbrt(x, digits, mode)), p[5], line);
        int mp = Midpoint(mode);
        if (mp >= 0) r.Expect("RootN/MidpointRounding", Show(FullDecimal.RootN(x, n, digits, (MidpointRounding)mp)), p[5], line);
        if (mode == RoundingMode.HalfEven) r.Expect("RootN/default mode", Show(FullDecimal.RootN(x, n, digits)), p[5], line);
    }, numbers: 1);

    [TestMethod]
    public void Pow() => RunFile("pow", (p, line, r) =>
    {
        var x = Num(p[1]);
        int n = int.Parse(p[2], CultureInfo.InvariantCulture);
        int digits = int.Parse(p[3], CultureInfo.InvariantCulture);
        var mode = Mode(p[4]);
        if (digits == 0)
        {
            r.Expect("Pow", Show(FullDecimal.Pow(x, n)), p[5], line);
            return;
        }
        r.Expect("Pow(digits)", Show(FullDecimal.Pow(x, n, digits, mode)), p[5], line);
        int mp = Midpoint(mode);
        if (mp >= 0) r.Expect("Pow/MidpointRounding", Show(FullDecimal.Pow(x, n, digits, (MidpointRounding)mp)), p[5], line);
        if (mode == RoundingMode.HalfEven) r.Expect("Pow/default mode", Show(FullDecimal.Pow(x, n, digits)), p[5], line);
    }, numbers: 1);

    [TestMethod]
    public void Exp() => RunFile("exp", (p, line, r) =>
    {
        var x = Num(p[1]);
        int digits = int.Parse(p[2], CultureInfo.InvariantCulture);
        r.Expect("Exp(digits)", Show(FullDecimal.Exp(x, digits, Mode(p[3]))), p[4], line);
        if (digits == 19 && p[3] == "HalfEven") r.Expect("Exp", Show(FullDecimal.Exp(x)), p[4], line);
        int mp = Midpoint(Mode(p[3]));
        if (mp >= 0) r.Expect("Exp/MidpointRounding", Show(FullDecimal.Exp(x, digits, (MidpointRounding)mp)), p[4], line);
    }, numbers: 1);

    [TestMethod]
    public void Ln() => RunFile("ln", (p, line, r) =>
    {
        var x = Num(p[1]);
        int digits = int.Parse(p[2], CultureInfo.InvariantCulture);
        r.Expect("Log(digits)", Show(FullDecimal.Log(x, digits, Mode(p[3]))), p[4], line);
        if (digits == 19 && p[3] == "HalfEven") r.Expect("Log", Show(FullDecimal.Log(x)), p[4], line);
    }, numbers: 1);

    private static void Log1(string op, Func<FullDecimal, FullDecimal> d, Func<FullDecimal, int, RoundingMode, FullDecimal> f) =>
        RunFile(op, (p, line, r) =>
        {
            var x = Num(p[1]);
            int digits = int.Parse(p[2], CultureInfo.InvariantCulture);
            var mode = Mode(p[3]);
            r.Expect(op, Show(f(x, digits, mode)), p[4], line);
            if (digits == 19 && mode == RoundingMode.HalfEven) r.Expect(op + "/default", Show(d(x)), p[4], line);
        }, numbers: 1);

    [TestMethod] public void Log10() => Log1("log10", FullDecimal.Log10, FullDecimal.Log10);
    [TestMethod] public void Log2() => Log1("log2", FullDecimal.Log2, FullDecimal.Log2);

    [TestMethod]
    public void LogBase() => RunFile("logb", (p, line, r) =>
    {
        var x = Num(p[1]);
        var b = Num(p[2]);
        int digits = int.Parse(p[3], CultureInfo.InvariantCulture);
        var mode = Mode(p[4]);
        r.Expect("Log(x, b, digits)", Show(FullDecimal.Log(x, b, digits, mode)), p[5], line);
        if (digits == 19 && mode == RoundingMode.HalfEven) r.Expect("Log(x, b)", Show(FullDecimal.Log(x, b)), p[5], line);
    });

    [TestMethod]
    public void PowFractional() => RunFile("powf", (p, line, r) =>
    {
        var x = Num(p[1]);
        var y = Num(p[2]);
        int digits = int.Parse(p[3], CultureInfo.InvariantCulture);
        var mode = Mode(p[4]);
        r.Expect("Pow(x, y)", Show(digits == 0 ? FullDecimal.Pow(x, y) : FullDecimal.Pow(x, y, digits, mode)), p[5], line);
        int mp = Midpoint(mode);
        if (digits > 0 && mp >= 0) r.Expect("Pow/MidpointRounding", Show(FullDecimal.Pow(x, y, digits, (MidpointRounding)mp)), p[5], line);
    });

    // trig.txt: "<function> <arguments> digits mode result" for the functions of stages 9c and 9d
    [TestMethod]
    public void Trig()
    {
        var report = new Report();
        foreach (string line in File.ReadLines(Path.Combine(VectorsDir(), "trig.txt")))
        {
            if (line.Length == 0 || line[0] == '#') continue;
            string[] f = line.Split(' ');
            string name = f[0];
            int nargs = name == "atan2" ? 2 : name == "pi" || name == "e" ? 0 : 1;
            var a = new FullDecimal[nargs];
            for (int i = 0; i < nargs; i++) a[i] = Num(f[1 + i]);
            int digits = int.Parse(f[1 + nargs], CultureInfo.InvariantCulture);
            var mode = Mode(f[2 + nargs]);
            string expected = f[3 + nargs];
            FullDecimal Call(int d, RoundingMode m) => name switch
            {
                "sin" => FullDecimal.Sin(a[0], d, m), "cos" => FullDecimal.Cos(a[0], d, m), "tan" => FullDecimal.Tan(a[0], d, m),
                "asin" => FullDecimal.Asin(a[0], d, m), "acos" => FullDecimal.Acos(a[0], d, m), "atan" => FullDecimal.Atan(a[0], d, m),
                "sinh" => FullDecimal.Sinh(a[0], d, m), "cosh" => FullDecimal.Cosh(a[0], d, m), "tanh" => FullDecimal.Tanh(a[0], d, m),
                "asinh" => FullDecimal.Asinh(a[0], d, m), "acosh" => FullDecimal.Acosh(a[0], d, m), "atanh" => FullDecimal.Atanh(a[0], d, m),
                "atan2" => FullDecimal.Atan2(a[0], a[1], d, m), "pi" => FullDecimal.Pi(d, m), "e" => FullDecimal.E(d, m),
                _ => throw new InvalidOperationException(name),
            };
            string got;
            try { got = Show(Call(digits, mode)); }
            catch (Exception ex) { got = "!" + ex.GetType().Name; }
            report.Expect(name, got, expected, line);
            if (digits == 19 && mode == RoundingMode.HalfEven && nargs > 0)
            {
                FullDecimal d = name switch
                {
                    "sin" => FullDecimal.Sin(a[0]), "cos" => FullDecimal.Cos(a[0]), "tan" => FullDecimal.Tan(a[0]),
                    "asin" => FullDecimal.Asin(a[0]), "acos" => FullDecimal.Acos(a[0]), "atan" => FullDecimal.Atan(a[0]),
                    "sinh" => FullDecimal.Sinh(a[0]), "cosh" => FullDecimal.Cosh(a[0]), "tanh" => FullDecimal.Tanh(a[0]),
                    "asinh" => FullDecimal.Asinh(a[0]), "acosh" => FullDecimal.Acosh(a[0]), "atanh" => FullDecimal.Atanh(a[0]),
                    _ => FullDecimal.Atan2(a[0], a[1]),
                };
                report.Expect(name + "/default", Show(d), expected, line);
            }
        }
        report.Done("trig");
    }
}
