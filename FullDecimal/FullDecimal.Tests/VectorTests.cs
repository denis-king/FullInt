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

    private static void RunFile(string op, Action<string[], string, Report> check)
    {
        var report = new Report();
        foreach (string line in File.ReadLines(Path.Combine(VectorsDir(), op + ".txt")))
        {
            if (line.Length == 0 || line[0] == '#') continue;
            string[] f = line.Split(' ');
            if (f[0] != op) continue;
            for (int i = 1; i <= 2; i++) CheckToken(f[i], line, report);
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
        report.Expect("Parse(token)", Show(FullDecimal.Parse(token)), token, line);
        report.Expect("Parse(ToString)", Show(FullDecimal.Parse(a.ToString())), token, line);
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
        r.Expect("Equals", (a == b).ToString(), (p[3] == "0").ToString(), line);
        if (c == 0) r.Expect("hash", b.GetHashCode().ToString(CultureInfo.InvariantCulture), a.GetHashCode().ToString(CultureInfo.InvariantCulture), line);
    });
}
