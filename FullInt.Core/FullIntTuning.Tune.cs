using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace FullNumerics
{
    /// <summary>The options of <see cref="FullIntTuning.TryTune"/>.</summary>
    public sealed class FullIntTuneOptions
    {
        /// <summary>Fewer candidates and rounds: a first look, noisier.</summary>
        public bool Quick { get; set; }

        /// <summary>The settings to tune (null or empty: all the tunable ones; "fft" only when named).</summary>
        public IReadOnlyCollection<string>? Only { get; set; }

        /// <summary>The progress and the measurements, line by line.</summary>
        public Action<string>? Log { get; set; }
    }

    // TryTune: the thresholds measured on this CPU (C++: Tuning::Tune in TuningRun.cpp, the same method).
    //
    // For each setting, in the order they depend on each other: candidates around its current value
    // (x 1/4 .. 4, a step of sqrt 2), the operation it decides timed at sizes around them - every
    // candidate at every size, interleaved, each a batch of >= 2 ms, the minimum over the rounds.
    // A candidate's score: the geometric mean over the sizes of its time / the best time at that
    // size. The best score wins, unless the current value is within 1.5% of it; then the winner and
    // the current value are timed again, the two alone with twice the rounds, and the change stays
    // only when it still wins by 1.5% (noise does not move a setting). Before anything is timed,
    // every task runs at every candidate and size, twice, with pauses (Exercise: the JIT).
    public static partial class FullIntTuning
    {
        // a change must win by more than this (time ratio 1 / Margin)
        private const double Margin = 1.015;

        private sealed class TuneTask
        {
            public TuneTask(string name, Func<int, Action> make, Func<int[], int[]>? sizes = null)
            {
                Name = name;
                Make = make;
                Sizes = sizes;
            }

            public string Name { get; }
            public Func<int, Action> Make { get; }                // the operation at size n
            public Func<int[], int[]>? Sizes { get; }             // from the candidates (null: them and 2·the largest)
        }

        /// <summary>
        /// Measures this CPU and sets the thresholds to the best values found, one after another in
        /// the order they depend on each other (Karatsuba before Toom-3 ...); a setting keeps its
        /// value unless another one is clearly faster. Runs on the calling thread for about a
        /// minute (Quick: about 20 s); keep the machine quiet meanwhile. Then <see cref="TrySave"/>
        /// writes the profile.
        /// </summary>
        /// <returns>False (and the reason) only when the results with the new values differ from
        /// the old ones; the old values are restored then.</returns>
        public static bool TryTune(FullIntTuneOptions? options, out string? error)
        {
            options ??= new FullIntTuneOptions();
            ApplyEnvironment();
            Action<string> log = options.Log ?? (_ => { });
            bool quick = options.Quick;
            double batchNs = quick ? 0.7e6 : 2e6;
            int rounds = quick ? 3 : 5;
            var only = options.Only is { Count: > 0 } ? new HashSet<string>(options.Only) : null;
            var rng = new Random(20261203);

            int[] saved = _settings.Select(s => s.RawValue).ToArray();
            var checkPairs = new List<(FullInt, FullInt)>();
            foreach (int n in new[] { 3, 37, 300, 1500, 7000, 20000 })
                checkPairs.Add((RandomWords(rng, n * 2), RandomWords(rng, n)));
            var before = Compute(checkPairs);

            IFullIntCore core = FullIntEngine.Core;
            bool ntt = Karatsuba.NativeNtt(core);

            Action Mul(int n)
            {
                FullInt a = RandomWords(rng, n), b = RandomWords(rng, n), r = new FullInt();
                return () => FullInt.Multiply(r, a, b);
            }
            Action Sqr(int n)
            {
                FullInt a = RandomWords(rng, n), r = new FullInt();
                return () => FullInt.Multiply(r, a, a);
            }
            Action MulLo(int n)
            {
                ulong[] a = RandomArray(rng, n), b = RandomArray(rng, n), r = new ulong[n];
                return () => Karatsuba.MultiplyLow(core, a, b, r);
            }
            Action Rem(int n, int k)   // a % b, a of k·n words, b of n
            {
                FullInt a = RandomWords(rng, n * k), b = RandomWords(rng, n), r = new FullInt();
                return () => FullInt.Remainder(r, a, b);
            }
            Action Quo(int n)
            {
                FullInt a = RandomWords(rng, n * 2), b = RandomWords(rng, n), r = new FullInt();
                return () => FullInt.Divide(r, a, b);
            }
            Action ToText(int n)
            {
                FullInt a = RandomWords(rng, n);
                string s = "";
                return () => s = a.ToString();
            }
            Action Parse(int digits)
            {
                string t = RandomDigits(rng, digits);
                FullInt r = new FullInt();
                return () => r = FullInt.Parse(t);
            }
            Func<int[], int[]> Scaled(int from, params double[] f) => _ => f.Select(x => (int)Math.Round(from * x)).ToArray();

            var tasks = new List<TuneTask>
            {
                new("kara", Mul),
                new("sqr", Sqr),
                new("toom3", Mul),
                new("toom4", Mul),
                new("toom6", Mul),
            };
            // with the NTT the FFT serves only beyond its lengths; without it its sizes take minutes: only when named
            if (ntt) tasks.Add(new("ntt", Mul));
            else if (only != null && only.Contains("fft")) tasks.Add(new("fft", Mul));
            tasks.Add(new("mullo", MulLo));
            tasks.Add(new("bz", n => Rem(n, 2)));
            tasks.Add(new("bzquotient", Quo));
            tasks.Add(new("bzsplit", Quo, Scaled(BurnikelZiegler.QuotientFrom, 1.0, 1.5, 2.0, 3.0, 4.0)));
            // Newton after Burnikel-Ziegler (it falls back to it), before the decimal conversions (they divide)
            tasks.Add(new("newton", n => Rem(n, 2)));
            tasks.Add(new("newtonlong", n => Rem(n, 4)));
            tasks.Add(new("cyclic", n => Rem(n, 2), _ =>
            {
                int t = Math.Min(NewtonDivision.Threshold, NewtonDivision.LongQuotientThreshold);
                return new[] { t, t * 3 / 2, t * 2, t * 3, t * 4 };
            }));
            tasks.Add(new("tostring", ToText));
            tasks.Add(new("shortwords", ToText));
            tasks.Add(new("fraction", ToText));
            tasks.Add(new("prepared", ToText, c => c.Select(x => 2 * x).Append(8 * c.Max()).ToArray()));   // ToString of n words divides by powers of about n / 2
            tasks.Add(new("parse", Parse));

            log($"CPU: {CpuId}, {Section}{(quick ? ", quick" : "")}");
            // off (shortwords on x64 / x86 / ARMv7): the kernel's own path is faster there
            tasks.RemoveAll(t => (only != null && !only.Contains(t.Name)) || Find(t.Name)!.RawValue == 0);
            int[] SizesOf(TuneTask task, int[] cands) =>
                (task.Sizes?.Invoke(cands) ?? cands.Append(2 * cands.Max()).ToArray()).Where(n => n >= 1).Distinct().OrderBy(n => n).ToArray();
            log("warm-up (the JIT): every task at every candidate and size, twice");
            Exercise(tasks.Select(t =>
            {
                var s = Find(t.Name)!;
                int[] cands = Candidates(s.RawValue, s.Min, quick);
                return (s, cands, SizesOf(t, cands).Select(t.Make).ToArray());
            }).ToList());

            foreach (var task in tasks)
            {
                var s = Find(task.Name)!;
                int current = s.RawValue;
                int[] cands = Candidates(current, s.Min, quick);
                int[] sizes = SizesOf(task, cands);
                Action[] ops = sizes.Select(task.Make).ToArray();
                log($"{task.Name}: sizes {string.Join(" ", sizes)}");   // before the measuring: where it is
                GC.Collect();
                GC.WaitForPendingFinalizers();

                double[,] time = Measure(s, cands, ops, rounds, batchNs);
                double[] score = new double[cands.Length];
                for (int k = 0; k < sizes.Length; k++)
                {
                    double best = double.MaxValue;
                    for (int c = 0; c < cands.Length; c++) best = Math.Min(best, time[c, k]);
                    for (int c = 0; c < cands.Length; c++) score[c] += Math.Log(time[c, k] / best);
                }
                int bestC = 0, currentC = 0;
                for (int c = 0; c < cands.Length; c++)
                {
                    score[c] = Math.Exp(score[c] / sizes.Length);
                    if (score[c] < score[bestC]) bestC = c;
                    if (cands[c] == current) currentC = c;
                }
                int chosen = score[currentC] <= score[bestC] * Margin ? current : cands[bestC];

                double confirmed = 1;
                if (chosen != current)
                {
                    double[,] pair = Measure(s, new[] { current, chosen }, ops, 2 * rounds + 1, batchNs);
                    double sum = 0;
                    for (int k = 0; k < sizes.Length; k++) sum += Math.Log(pair[1, k] / pair[0, k]);
                    confirmed = Math.Exp(sum / sizes.Length);
                    if (confirmed * Margin > 1) chosen = current;
                }
                s.RawValue = chosen;

                for (int c = 0; c < cands.Length; c++)
                {
                    var line = new System.Text.StringBuilder();
                    line.Append(string.Format(CultureInfo.InvariantCulture, "  {0,7}  {1,6:F3} ", cands[c], score[c]));
                    for (int k = 0; k < sizes.Length; k++)
                    {
                        double best = double.MaxValue;
                        for (int x = 0; x < cands.Length; x++) best = Math.Min(best, time[x, k]);
                        line.Append(string.Format(CultureInfo.InvariantCulture, " {0,5:F2}", time[c, k] / best));
                    }
                    if (cands[c] == current) line.Append("  (was)");
                    if (cands[c] == chosen) line.Append("  <-");
                    log(line.ToString());
                }
                string verdict = chosen == current ? " kept" : " -> " + chosen;
                if (confirmed != 1)
                    verdict += string.Format(CultureInfo.InvariantCulture, " (confirmed: {0:F3} of its time)", confirmed) + (chosen == current ? " - not enough" : "");
                log($"{task.Name}: {current}{verdict}");
            }

            if (!Same(Compute(checkPairs), before))
            {
                for (int i = 0; i < saved.Length; i++) _settings[i].RawValue = saved[i];
                error = "the results with the tuned settings differ from the previous ones: a bug - the settings restored";
                return false;
            }
            error = null;
            return true;
        }

        // The JIT compiles a method for good (tier 1, with Dynamic PGO) once: after 30 calls and a
        // pause of ~100 ms, laid out by the paths it has seen run until then. Warmed up at the
        // default thresholds only, the paths of the other candidates (a deeper Karatsuba recursion
        // ...) ran cold and slow, and the measurements favoured the defaults' neighbours by up to
        // 3x at 16-64 words. So before anything is timed: every task at every candidate and size,
        // twice, with pauses for the compiler.
        private static void Exercise(List<(FullIntSetting Setting, int[] Values, Action[] Ops)> plans)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (var (s, values, ops) in plans)
                {
                    int keep = s.RawValue;
                    foreach (var op in ops)
                        foreach (int v in values)
                        {
                            s.RawValue = v;
                            var sw = Stopwatch.StartNew();
                            for (int i = 0; i < 40 && (i < 2 || sw.ElapsedMilliseconds < 5); i++) op();
                        }
                    s.RawValue = keep;
                }
                Thread.Sleep(300);
            }
        }

        // time[c, k]: the setting at values[c], ops[k]; each a batch of >= batchNs, the minimum over
        // the rounds, the values interleaved in a different order each round
        private static double[,] Measure(FullIntSetting s, int[] values, Action[] ops, int rounds, double batchNs)
        {
            var time = new double[values.Length, ops.Length];
            int keep = s.RawValue;
            for (int k = 0; k < ops.Length; k++)
            {
                var iters = new long[values.Length];
                for (int c = 0; c < values.Length; c++)
                {
                    s.RawValue = values[c];
                    iters[c] = ItersFor(ops[k], batchNs);
                    time[c, k] = double.MaxValue;
                }
                for (int round = 0; round < rounds; round++)
                    for (int i = 0; i < values.Length; i++)
                    {
                        int c = (i + round) % values.Length;
                        s.RawValue = values[c];
                        time[c, k] = Math.Min(time[c, k], BatchNs(ops[k], iters[c]));
                    }
            }
            s.RawValue = keep;
            return time;
        }

        private static double BatchNs(Action f, long iters)
        {
            long t0 = Stopwatch.GetTimestamp();
            for (long i = 0; i < iters; i++) f();
            return (Stopwatch.GetTimestamp() - t0) * (1e9 / Stopwatch.Frequency) / iters;
        }

        private static long ItersFor(Action f, double targetNs)
        {
            f();
            double per = Math.Max(BatchNs(f, 1), 1.0);
            per = Math.Min(per, BatchNs(f, 2));
            return Math.Max(1L, (long)(targetNs / per));
        }

        private static int[] Candidates(int x, int min, bool quick)
        {
            double[] factors = quick ? new[] { 0.25, 0.5, 1, 2, 4 } : new[] { 0.25, 0.354, 0.5, 0.707, 1, 1.414, 2, 2.83, 4 };
            var c = new List<int>();
            foreach (double f in factors)
            {
                int v = (int)Math.Round(x * f, MidpointRounding.AwayFromZero);
                if (v > 16 && f != 1) v = (v + 2) / 4 * 4;   // round numbers, the current value exact
                if (v >= min) c.Add(v);
            }
            return c.Distinct().OrderBy(v => v).ToArray();
        }

        private static ulong[] RandomArray(Random rng, int n)
        {
            var w = new ulong[n];
            var bytes = new byte[8];
            for (int i = 0; i < n; i++)
            {
                rng.NextBytes(bytes);
                w[i] = BitConverter.ToUInt64(bytes, 0);
            }
            return w;
        }

        private static FullInt RandomWords(Random rng, int n)
        {
            var w = RandomArray(rng, n);
            w[n - 1] |= 1UL << 63;   // exactly n words
            return FullInt.FromWords(w, WordOrder.LeastSignificantFirst);
        }

        private static string RandomDigits(Random rng, int n)
        {
            var c = new char[n];
            for (int i = 0; i < n; i++) c[i] = (char)('0' + rng.Next(10));
            c[0] = (char)('1' + rng.Next(9));
            return new string(c);
        }

        // the results with the current settings, to check the tuned ones against
        private static List<object> Compute(List<(FullInt, FullInt)> pairs)
        {
            var f = new List<object>();
            foreach (var (a, b) in pairs)
            {
                FullInt q = FullInt.DivRem(a * b + a, b, out FullInt r);
                f.Add(a * b);
                f.Add(a * a);
                f.Add(q);
                f.Add(r);
                f.Add(a / b);
                string t = (a * b).ToString();
                f.Add(t);
                f.Add(FullInt.Parse(t));
            }
            return f;
        }

        private static bool Same(List<object> x, List<object> y) => x.Count == y.Count && x.Zip(y, (a, b) => a.Equals(b)).All(e => e);
    }
}
