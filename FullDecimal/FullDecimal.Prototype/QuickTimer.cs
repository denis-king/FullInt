using System;
using System.Diagnostics;
using System.Threading;

namespace FullNumerics.Prototype
{
    /// <summary>A quick A/B timer for iterating on the compact path: min over runs, ns per op.</summary>
    internal static class QuickTimer
    {
        public static int Run()
        {
            var b = new CompactVsDecimal();
            b.Setup();
            Console.WriteLine($"runtime {Environment.Version}");
            (string, Action)[] cases =
            {
                ("Decimal_Add", () => b.Decimal_Add()), ("B96_Add", () => b.B96_Add()), ("Proto_Add", () => b.Proto_Add()),
                ("Decimal_AddScales", () => b.Decimal_AddScales()), ("B96_AddScales", () => b.B96_AddScales()),
                ("Decimal_Mul", () => b.Decimal_Mul()), ("B96_Mul", () => b.B96_Mul()), ("Proto_Mul", () => b.Proto_Mul()),
                ("Decimal_Div", () => b.Decimal_Div()), ("B96_Div", () => b.B96_Div()),
                ("Decimal_Chain", () => b.Decimal_Chain()), ("B96_Chain", () => b.B96_Chain()),
                ("X_B96_Add_Field", () => b.X_B96_Add_Field()), ("X_B96_Mul_Field", () => b.X_B96_Mul_Field()),
                ("X_E16_Add", () => b.X_E16_Add()), ("X_E16_Mul", () => b.X_E16_Mul()), ("X_E16_Mul1", () => b.X_E16_Mul1()),
                ("X_B96_AddNI", () => b.X_B96_AddNI()), ("X_B96_MulNI", () => b.X_B96_MulNI()),
            };
            foreach (var (_, f) in cases) for (int i = 0; i < 3000; i++) f();   // warm up, tier up
            // rounds interleaved (a slow round hits every case alike); min per case
            var best = new double[cases.Length];
            for (int c = 0; c < best.Length; c++) best[c] = double.MaxValue;
            for (int round = 0; round < 25; round++)
                for (int c = 0; c < cases.Length; c++)
                {
                    var f = cases[c].Item2;
                    var sw = Stopwatch.StartNew();
                    for (int i = 0; i < 100; i++) f();
                    sw.Stop();
                    best[c] = Math.Min(best[c], sw.Elapsed.TotalMilliseconds * 1e6 / (100.0 * 1024));
                }
            for (int c = 0; c < cases.Length; c++) Console.WriteLine($"{cases[c].Item1,-18} {best[c],7:F2} ns");
            return 0;
        }
    }
}
