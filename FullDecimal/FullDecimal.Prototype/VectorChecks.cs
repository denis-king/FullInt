using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;

namespace FullNumerics.Prototype
{
    /// <summary>
    /// The C# vector harness of stage 2 (design §7), run here against the prototype: reads
    /// FullDecimal/vectors/*.txt ("op a b [params] result", numbers as mantissa e exponent) and
    /// checks the operations the prototype has (+ - x, the default-path /, Divide(digits) with
    /// HalfEven, cmp) on ProtoDecimal and Proto96. The rest is counted as skipped. From stage 4 the
    /// same reader runs against FullDecimal.
    /// </summary>
    internal static class VectorChecks
    {
        static int _checks, _failures, _skipped;
        static readonly Dictionary<string, int> _skippedByOp = new();

        public static int Run(string dir)
        {
            if (!Directory.Exists(dir)) { Console.WriteLine($"no vectors in {dir}"); return 2; }
            foreach (string file in Directory.GetFiles(dir, "*.txt"))
            {
                int lineNo = 0;
                foreach (string raw in File.ReadLines(file))
                {
                    lineNo++;
                    if (raw.Length == 0 || raw[0] == '#') continue;
                    string[] f = raw.Split(' ');
                    try { Case(f); }
                    catch (Exception e)
                    {
                        Fail($"{Path.GetFileName(file)}:{lineNo}: {e.GetType().Name} {e.Message} in: {Short(raw)}");
                    }
                }
            }
            Console.WriteLine($"vector checks: {_checks}, failures: {_failures}, skipped: {_skipped}");
            foreach (var kv in _skippedByOp) Console.WriteLine($"  skipped {kv.Key}: {kv.Value} (not in the prototype)");
            return _failures == 0 ? 0 : 1;
        }

        static void Case(string[] f)
        {
            string op = f[0];
            switch (op)
            {
                case "add": case "sub": case "mul": case "div":
                {
                    ProtoDecimal a = Num(f[1]), b = Num(f[2]);
                    string expected = f[3];
                    Expect(f, op, () => Show(Apply(op, a, b)), expected);
                    Expect(f, op + "/B96", () => Show(Apply96(op, Proto96.FromProto(a), Proto96.FromProto(b)).ToProto()), expected);
                    break;
                }
                case "divd":
                {
                    if (f[4] != "HalfEven") { Skip(op + " " + f[4]); break; }
                    ProtoDecimal a = Num(f[1]), b = Num(f[2]);
                    int digits = int.Parse(f[3], CultureInfo.InvariantCulture);
                    Expect(f, op, () => Show(ProtoDecimal.Divide(a, b, digits)), f[5]);
                    break;
                }
                case "cmp":
                {
                    ProtoDecimal x = Num(f[1]), y = Num(f[2]);
                    Expect(f, op, () => Compare(x, y).ToString(CultureInfo.InvariantCulture), f[3]);
                    break;
                }
                default:
                    Skip(op);
                    break;
            }
        }

        // D5: by sign, then the adjusted exponent (digits - scale), only then aligned - never a
        // subtraction across a huge scale difference (1e-1073741760 against 1e1073741760)
        static int Compare(ProtoDecimal x, ProtoDecimal y)
        {
            int sx = x.IsZero ? 0 : x.IsNegative ? -1 : 1, sy = y.IsZero ? 0 : y.IsNegative ? -1 : 1;
            if (sx != sy) return sx.CompareTo(sy);
            if (sx == 0) return 0;
            BigInteger mx = BigInteger.Abs(Reference.Of(x).M), my = BigInteger.Abs(Reference.Of(y).M);
            long ax = mx.ToString(CultureInfo.InvariantCulture).Length - (long)x.Scale;
            long ay = my.ToString(CultureInfo.InvariantCulture).Length - (long)y.Scale;
            int mag;
            if (ax != ay) mag = ax.CompareTo(ay);
            else
            {
                int s = Math.Max(x.Scale, y.Scale);   // equal adjusted exponents: the alignment is bounded by the digits
                mag = (mx * BigInteger.Pow(10, s - x.Scale)).CompareTo(my * BigInteger.Pow(10, s - y.Scale));
            }
            return sx * mag;
        }

        static ProtoDecimal Apply(string op, ProtoDecimal a, ProtoDecimal b) => op switch
        {
            "add" => a + b, "sub" => a - b, "mul" => a * b, _ => a / b,
        };

        static Proto96 Apply96(string op, Proto96 a, Proto96 b) => op switch
        {
            "add" => a + b, "sub" => a - b, "mul" => a * b, _ => a / b,
        };

        static void Expect(string[] f, string what, Func<string> compute, string expected)
        {
            _checks++;
            string got;
            try { got = compute(); }
            catch (DivideByZeroException) { got = "!DivideByZero"; }
            catch (OverflowException) { got = "!Overflow"; }
            if (got != expected) Fail($"{what}: {Short(string.Join(" ", f))}: got {Short(got)}");
        }

        static void Fail(string message)
        {
            _failures++;
            if (_failures <= 20) Console.WriteLine(message);
        }

        static void Skip(string op)
        {
            _skipped++;
            _skippedByOp[op] = _skippedByOp.TryGetValue(op, out int n) ? n + 1 : 1;
        }

        // "<signed mantissa>e<exponent>", exponent = -scale
        internal static ProtoDecimal Num(string s)
        {
            int e = s.IndexOf('e');
            FullInt m = FullInt.Parse(s.Substring(0, e), CultureInfo.InvariantCulture);
            long exponent = long.Parse(s.Substring(e + 1), CultureInfo.InvariantCulture);
            return ProtoDecimal.FromBig(m, checked((int)-exponent));
        }

        internal static string Show(ProtoDecimal x)
        {
            BigInteger m = Reference.Of(x).M;
            return m.ToString(CultureInfo.InvariantCulture) + "e" + (-(long)x.Scale).ToString(CultureInfo.InvariantCulture);
        }

        static string Short(string s) => s.Length <= 200 ? s : s.Substring(0, 200) + "...";
    }
}
