using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace FullNumerics.DecimalBenchmarks
{
    /// <summary>
    /// The quick timer: every case warmed up (two passes with pauses, so that the JIT's tiers settle
    /// for every library alike), its batch calibrated to about 1 ms, then interleaved rounds (a slow
    /// moment of a busy machine hits every case of the round) and the minimum per case. Compare the
    /// columns of one run, not runs.
    /// </summary>
    internal static class Quick
    {
        public static int Run(string[] filters)
        {
            var cases = Cases.All().Where(c => filters.Length == 0 || filters.Any(f => c.Op.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            Console.WriteLine($"runtime {Environment.Version}, {(Environment.Is64BitProcess ? 64 : 32)}-bit, {cases.Count} cases");
            var batch = new int[cases.Count];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < cases.Count; i++)
                {
                    var sw = Stopwatch.StartNew();
                    int n = 0;
                    do { cases[i].Run(); n++; } while (sw.Elapsed.TotalMilliseconds < (pass == 0 ? 30 : 60) && n < 200000);
                    batch[i] = Math.Max(1, (int)(n / sw.Elapsed.TotalMilliseconds));    // about 1 ms
                }
                Thread.Sleep(500);
            }
            var best = Enumerable.Repeat(double.MaxValue, cases.Count).ToArray();
            for (int round = 0; round < 15; round++)
                for (int i = 0; i < cases.Count; i++)
                {
                    var run = cases[i].Run;
                    int n = batch[i];
                    var sw = Stopwatch.StartNew();
                    for (int k = 0; k < n; k++) run();
                    sw.Stop();
                    best[i] = Math.Min(best[i], sw.Elapsed.TotalMilliseconds * 1e6 / n);
                }
            // bytes allocated a call (deterministic, unlike the time on a busy machine)
            var bytes = new double[cases.Count];
#if NET
            for (int i = 0; i < cases.Count; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int k = 0; k < 100; k++) cases[i].Run();
                bytes[i] = (GC.GetAllocatedBytesForCurrentThread() - before) / 100.0;
            }
#endif
            // one row per operation, one column per library; the ratio to FullDecimal
            var impls = Cases.Impls.Where(m => cases.Any(c => c.Impl == m)).ToList();
            Console.WriteLine(string.Format("{0,-36}", "operation") + string.Concat(impls.Select(m => $"{m,22}")));
            foreach (var op in cases.Select(c => c.Op).Distinct())
            {
                double fd = Index(cases, op, Cases.FD) is int f and >= 0 ? best[f] : double.NaN;
                var line = string.Format("{0,-36}", op);
                foreach (var m in impls)
                {
                    int i = Index(cases, op, m);
                    line += i < 0 ? $"{"",22}" : m == Cases.FD ? $"{Show(best[i]) + $" {bytes[i],5:F0}B",22}" : $"{Show(best[i]) + $" ({best[i] / fd:F2}x) {bytes[i],5:F0}B",22}";
                }
                Console.WriteLine(line);
            }
            return 0;
        }

        private static int Index(List<Case> cases, string op, string impl) => cases.FindIndex(c => c.Op == op && c.Impl == impl);

        private static string Show(double ns) =>
            ns < 1000 ? $"{ns:F1} ns" : ns < 1e6 ? $"{ns / 1e3:F2} us" : $"{ns / 1e6:F2} ms";
    }
}
