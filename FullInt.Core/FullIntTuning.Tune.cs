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

        /// <summary>
        /// At the end: products, divisions, ToString and Parse of 16384 and 65536 words (Quick: 16384)
        /// with the old and the new values; where the new ones lose by more than 3%, the changed
        /// settings are put back one by one, last first, each kept back if that wins 1.5% there.
        /// Default: true.
        /// </summary>
        public bool LargeCheck { get; set; } = true;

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
            public TuneTask(string name, Func<int, Action> make, Func<int[], int[]>? sizes = null, int group = -1)
            {
                Name = name;
                Make = make;
                Sizes = sizes;
                Group = group;
            }

            public string Name { get; }
            public int Group { get; }                             // a kernel version's group (KernelChoice), -1: a threshold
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
        public static bool TryTune(FullIntTuneOptions? options, out string? error) =>
            Tune(options ?? new FullIntTuneOptions(), background: false, out error);

        // The thresholds are tried in the tuner's own snapshot (box.Cfg: the operations it times take
        // it explicitly), the shared settings untouched until the end, when the tuned ones are
        // published at once. background: the kernel versions left as they are (they switch the
        // core's dispatch for every thread: only the foreground TryTune tries them).
        private static bool Tune(FullIntTuneOptions options, bool background, out string? error)
        {
            ApplyStartup();
            Action<string> log = options.Log ?? (_ => { });
            bool quick = options.Quick;
            double batchNs = quick ? 0.7e6 : 2e6;
            int rounds = quick ? 3 : 5;
            var only = options.Only is { Count: > 0 } ? new HashSet<string>(options.Only) : null;
            var rng = new Random(20261203);

            int[] saved = _settings.Select(s => s.RawValue).ToArray();
            var box = new TrialBox { Cfg = SettingsSnapshot.Current.Clone() };
            FullIntEngine engine = FullIntEngine.Instance;
            var checkPairs = new List<(FullInt, FullInt)>();
            foreach (int n in new[] { 3, 37, 300, 1500, 7000, 20000 })
                checkPairs.Add((RandomWords(rng, n * 2), RandomWords(rng, n)));
            var before = Compute(checkPairs, box.Cfg);

            IFullIntCore core = FullIntEngine.Core;
            bool ntt = Karatsuba.NativeNtt(core);

            Action Mul(int n)
            {
                FullInt a = RandomWords(rng, n), b = RandomWords(rng, n), r = new FullInt();
                return () => engine.multInto(r, a, b, box.Cfg);
            }
            Action Sqr(int n)
            {
                FullInt a = RandomWords(rng, n), r = new FullInt();
                return () => engine.multInto(r, a, a, box.Cfg);
            }
            Action MulLo(int n)
            {
                ulong[] a = RandomArray(rng, n), b = RandomArray(rng, n), r = new ulong[n];
                return () => Karatsuba.MultiplyLow(core, a, b, r, box.Cfg);
            }
            Action Rem(int n, int k)   // a % b, a of k·n words, b of n
            {
                FullInt a = RandomWords(rng, n * k), b = RandomWords(rng, n), r = new FullInt();
                return () => r = engine.mod(a, b, box.Cfg);
            }
            Action Quo(int n)
            {
                FullInt a = RandomWords(rng, n * 2), b = RandomWords(rng, n), r = new FullInt();
                return () => r = engine.div(a, b, box.Cfg);
            }
            Action ToText(int n)
            {
                FullInt a = RandomWords(rng, n);
                string s = "";
                return () => s = engine.ToDecString(a, box.Cfg);
            }
            Action Parse(int digits)
            {
                string t = RandomDigits(rng, digits);
                FullInt r = new FullInt();
                return () => r = engine.ToFullInt(t, box.Cfg);
            }
            Func<int[], int[]> Scaled(int from, params double[] f) => _ => f.Select(x => (int)Math.Round(from * x)).ToArray();
            Func<int[], int[]> Fixed(params int[] sizes) => _ => sizes;
            Action Products(int n)   // the kmul group: products, squares, short products
            {
                Action m = Mul(n), s = Sqr(n), l = MulLo(n);
                return () => { m(); s(); l(); };
            }
            Action Logic(int n)      // the klogic group; Compare of equal values: the whole length
            {
                FullInt a = RandomWords(rng, n), b = RandomWords(rng, n), c = new FullInt(), r = new FullInt();
                FullInt.Or(c, a, a);
                return () =>
                {
                    FullInt.And(r, a, b);
                    FullInt.Xor(r, a, b);
                    FullInt.ShiftLeft(r, a, 7);
                    FullInt.Compare(a, c);
                };
            }
            Action Divisions(int n)  // the kdiv group: a % b and a / b (2n / n), the division by a word of 16n
            {
                Action rem = Rem(n, 2), quo = Quo(n);
                FullInt w = RandomWords(rng, 16 * n), d = RandomWords(rng, 1), r = new FullInt();
                return () => { rem(); quo(); FullInt.Remainder(r, w, d); };
            }

            // the kernel versions first: every threshold is measured on them
            var tasks = new List<TuneTask>
            {
                new("kmul", Products, Fixed(2, 4, 8, 16, 32, 64, 256), KernelChoice.Mul),
                new("klogic", Logic, Fixed(4, 16, 64, 256, 1024), KernelChoice.Logic),
                new("kdiv", Divisions, Fixed(2, 3, 4, 8, 16, 32, 64), KernelChoice.Div),
                new("ktodec", ToText, Fixed(2, 4, 8, 16, 32, 64), KernelChoice.ToDec),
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
            tasks.Add(new("bzsplit", Quo, c => Scaled(box.Cfg.BzQuotient, 1.0, 1.5, 2.0, 3.0, 4.0)(c)));
            // Newton after Burnikel-Ziegler (it falls back to it), before the decimal conversions (they divide)
            tasks.Add(new("newton", n => Rem(n, 2)));
            tasks.Add(new("newtonlong", n => Rem(n, 4)));
            tasks.Add(new("cyclic", n => Rem(n, 2), _ =>
            {
                int t = Math.Min(box.Cfg.Newton, box.Cfg.NewtonLong);
                return new[] { t, t * 3 / 2, t * 2, t * 3, t * 4 };
            }));
            tasks.Add(new("tostring", ToText));
            tasks.Add(new("shortwords", ToText));
            tasks.Add(new("fraction", ToText));
            tasks.Add(new("prepared", ToText, c => c.Select(x => 2 * x).Append(8 * c.Max()).ToArray()));   // ToString of n words divides by powers of about n / 2
            tasks.Add(new("parse", Parse));

            log($"CPU: {CpuId}, family '{CpuFamily}', {Section}{(quick ? ", quick" : "")}");
            // off (shortwords on x64 / x86 / ARMv7): the kernel's own path is faster there; a kernel
            // group with one version on this CPU: nothing to choose
            tasks.RemoveAll(t => (only != null && !only.Contains(t.Name))
                || (t.Group < 0 ? Find(t.Name)!.SnapGet!(box.Cfg) == 0 : background || KernelChoice.Options(t.Group).Length < 2));
            int[] SizesOf(TuneTask task, int[] cands) =>
                (task.Sizes?.Invoke(cands) ?? cands.Append(2 * cands.Max()).ToArray()).Where(n => n >= 1).Distinct().OrderBy(n => n).ToArray();
            // a kernel group: the versions this CPU runs (the current one: auto resolved); a threshold: around its value
            int CurrentOf(TuneTask t) => t.Group >= 0 ? KernelChoice.Resolved(t.Group) : Find(t.Name)!.SnapGet!(box.Cfg);
            int[] CandidatesOf(TuneTask t) => t.Group >= 0 ? KernelChoice.Options(t.Group) : Candidates(CurrentOf(t), Find(t.Name)!.Min, quick);
            log("warm-up (the JIT): every task at every candidate and size, twice");
            Exercise(box, tasks.Select(t =>
            {
                var s = Find(t.Name)!;
                int[] cands = CandidatesOf(t);
                return (s, cands, SizesOf(t, cands).Select(t.Make).ToArray());
            }).ToList());

            foreach (var task in tasks)
            {
                var s = Find(task.Name)!;
                int was = task.Group >= 0 ? s.RawValue : 0;   // a kernel group: auto stays auto when its version wins
                int current = CurrentOf(task);
                int[] cands = CandidatesOf(task);
                int[] sizes = SizesOf(task, cands);
                Action[] ops = sizes.Select(task.Make).ToArray();
                log($"{task.Name}: sizes {string.Join(" ", sizes)}");   // before the measuring: where it is
                GC.Collect();
                GC.WaitForPendingFinalizers();

                double[,] time = Measure(box, s, cands, ops, rounds, batchNs);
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
                    double[,] pair = Measure(box, s, new[] { current, chosen }, ops, 2 * rounds + 1, batchNs);
                    double sum = 0;
                    for (int k = 0; k < sizes.Length; k++) sum += Math.Log(pair[1, k] / pair[0, k]);
                    confirmed = Math.Exp(sum / sizes.Length);
                    if (confirmed * Margin > 1) chosen = current;
                }
                if (task.Group >= 0) s.RawValue = chosen == current ? was : chosen;
                else box.Cfg = With(box.Cfg, s, chosen);

                for (int c = 0; c < cands.Length; c++)
                {
                    var line = new System.Text.StringBuilder();
                    line.Append(string.Format(CultureInfo.InvariantCulture, "  {0,8}  {1,6:F3} ", s.Format(cands[c]), score[c]));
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
                string verdict = chosen == current ? " kept" : " -> " + s.Format(chosen);
                if (confirmed != 1)
                    verdict += string.Format(CultureInfo.InvariantCulture, " (confirmed: {0:F3} of its time)", confirmed) + (chosen == current ? " - not enough" : "");
                log($"{task.Name}: {s.Format(current)}{(task.Group >= 0 && was == KernelChoice.Auto ? " (auto)" : "")}{verdict}");
            }

            if (options.LargeCheck) LargeSizes(box, tasks.Select(t => t.Name).ToList(), saved, quick, rounds, batchNs, log, Mul, n => Rem(n, 2), Quo, ToText, Parse);

            if (!Same(Compute(checkPairs, box.Cfg), before))
            {
                for (int i = 0; i < saved.Length; i++)
                    if (_settings[i].SnapGet == null) _settings[i].RawValue = saved[i];   // the kernel versions back; the thresholds were never published
                error = "the results with the tuned settings differ from the previous ones: a bug - the settings restored";
                return false;
            }
            // the tuned thresholds published at once, over whatever else changed meanwhile
            var tuned = box.Cfg;
            SettingsSnapshot.Set(c =>
            {
                foreach (var st in _settings)
                    if (st.SnapGet != null) st.SnapSet!(c, st.SnapGet(tuned));
            });
            error = null;
            return true;
        }

        // the tuner's snapshot, read by the operations it times
        private sealed class TrialBox
        {
            public SettingsSnapshot Cfg = null!;
        }

        // a copy of cfg with the threshold s at v
        private static SettingsSnapshot With(SettingsSnapshot cfg, FullIntSetting s, int v)
        {
            var c = cfg.Clone();
            s.SnapSet!(c, v);
            return c;
        }

        // The JIT compiles a method for good (tier 1, with Dynamic PGO) once: after 30 calls and a
        // pause of ~100 ms, laid out by the paths it has seen run until then. Warmed up at the
        // default thresholds only, the paths of the other candidates (a deeper Karatsuba recursion
        // ...) ran cold and slow, and the measurements favoured the defaults' neighbours by up to
        // 3x at 16-64 words. So before anything is timed: every task at every candidate and size,
        // twice, with pauses for the compiler.
        private static void Exercise(TrialBox box, List<(FullIntSetting Setting, int[] Values, Action[] Ops)> plans)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (var (s, values, ops) in plans)
                {
                    int keep = s.SnapGet == null ? s.RawValue : 0;
                    var keepCfg = box.Cfg;
                    foreach (var op in ops)
                        foreach (int v in values)
                        {
                            SelectValue(box, s, v, keepCfg);
                            var sw = Stopwatch.StartNew();
                            for (int i = 0; i < 40 && (i < 2 || sw.ElapsedMilliseconds < 5); i++) op();
                        }
                    if (s.SnapGet == null) s.RawValue = keep;
                    box.Cfg = keepCfg;
                }
                Thread.Sleep(300);
            }
        }

        // the value v of s for the operations timed next: a threshold in the tuner's snapshot (a copy
        // of baseCfg), a kernel version in the core's dispatch
        private static void SelectValue(TrialBox box, FullIntSetting s, int v, SettingsSnapshot baseCfg)
        {
            if (s.SnapGet != null) box.Cfg = With(baseCfg, s, v);
            else s.RawValue = v;
        }

        // The large sizes, beyond the windows the settings were measured in: the old values against the
        // new; where the new lose, the changed settings put back one by one (the last tuned first).
        private static void LargeSizes(TrialBox box, List<string> order, int[] saved, bool quick, int rounds, double batchNs, Action<string> log,
            Func<int, Action> mul, Func<int, Action> rem, Func<int, Action> quo, Func<int, Action> toText, Func<int, Action> parse)
        {
            var baseCfg = box.Cfg;
            int[] tuned = _settings.Select(s => s.SnapGet != null ? s.SnapGet(baseCfg) : s.RawValue).ToArray();
            if (tuned.SequenceEqual(saved)) return;
            void Apply(int[] v)
            {
                var c = baseCfg.Clone();
                for (int i = 0; i < v.Length; i++)
                    if (_settings[i].SnapSet != null) _settings[i].SnapSet!(c, v[i]);
                    else _settings[i].RawValue = v[i];
                box.Cfg = c;
            }
            var cells = new List<(string Name, Action Op)>();
            foreach (int n in quick ? new[] { 16384 } : new[] { 16384, 65536 })
            {
                cells.Add(("mul " + n, mul(n)));
                cells.Add(("a % b " + n, rem(n)));
                cells.Add(("a / b " + n, quo(n)));
                cells.Add(("ToString " + n, toText(n)));
                cells.Add(("Parse " + n * 19, parse(n * 19)));
            }
            var iters = new long[cells.Count];
            // the JIT: every cell under both configurations first, a pause
            foreach (var config in new[] { saved, tuned })
            {
                Apply(config);
                foreach (var cell in cells) { cell.Op(); cell.Op(); }
            }
            Thread.Sleep(300);
            Apply(tuned);
            for (int k = 0; k < cells.Count; k++) iters[k] = ItersFor(cells[k].Op, batchNs);

            double[,] TimeOf(int[][] configs, List<int> which)
            {
                var t = new double[configs.Length, which.Count];
                for (int k = 0; k < which.Count; k++)
                {
                    for (int c = 0; c < configs.Length; c++) t[c, k] = double.MaxValue;
                    for (int round = 0; round < rounds; round++)
                        for (int i = 0; i < configs.Length; i++)
                        {
                            int c = (i + round) % configs.Length;
                            Apply(configs[c]);
                            t[c, k] = Math.Min(t[c, k], BatchNs(cells[which[k]].Op, iters[which[k]]));
                        }
                }
                return t;
            }

            var all = Enumerable.Range(0, cells.Count).ToList();
            var first = TimeOf(new[] { saved, tuned }, all);
            var lost = new List<int>();
            var line = new System.Text.StringBuilder("large sizes, new / old:");
            for (int k = 0; k < all.Count; k++)
            {
                double r = first[1, k] / first[0, k];
                line.Append(string.Format(CultureInfo.InvariantCulture, " {0} {1:F3};", cells[k].Name, r));
                if (r > 1.03) lost.Add(k);
            }
            log(line.ToString());
            for (int i = order.Count - 1; i >= 0 && lost.Count > 0; i--)
            {
                int idx = Array.FindIndex(_settings, s => s.Name == order[i]);
                if (idx < 0 || tuned[idx] == saved[idx]) continue;
                int[] back = (int[])tuned.Clone();
                back[idx] = saved[idx];
                var p = TimeOf(new[] { tuned, back }, lost);
                double sum = 0;
                for (int k = 0; k < lost.Count; k++) sum += Math.Log(p[1, k] / p[0, k]);
                double g = Math.Exp(sum / lost.Count);
                bool keep = g * Margin < 1;
                log(string.Format(CultureInfo.InvariantCulture, "{0} put back to {1}: {2:F3} of the time there{3}", order[i], _settings[idx].Format(saved[idx]), g, keep ? " - kept back" : ""));
                if (!keep) continue;
                tuned = back;
                var again = TimeOf(new[] { saved, tuned }, lost);
                lost = lost.Where((k, j) => again[1, j] / again[0, j] > 1.03).ToList();
            }
            if (lost.Count > 0) log("large sizes still slower: " + string.Join(", ", lost.Select(k => cells[k].Name)));
            Apply(tuned);
        }

        // time[c, k]: the setting at values[c], ops[k]; each a batch of >= batchNs, the minimum over
        // the rounds, the values interleaved in a different order each round
        private static double[,] Measure(TrialBox box, FullIntSetting s, int[] values, Action[] ops, int rounds, double batchNs)
        {
            var time = new double[values.Length, ops.Length];
            int keep = s.SnapGet == null ? s.RawValue : 0;
            var keepCfg = box.Cfg;
            // a threshold: one snapshot per value, made before the timing
            var cfgs = values.Select(v => s.SnapGet != null ? With(keepCfg, s, v) : keepCfg).ToArray();
            void Use(int c) { if (s.SnapGet != null) box.Cfg = cfgs[c]; else s.RawValue = values[c]; }
            for (int k = 0; k < ops.Length; k++)
            {
                var iters = new long[values.Length];
                for (int c = 0; c < values.Length; c++)
                {
                    Use(c);
                    iters[c] = ItersFor(ops[k], batchNs);
                    time[c, k] = double.MaxValue;
                }
                for (int round = 0; round < rounds; round++)
                    for (int i = 0; i < values.Length; i++)
                    {
                        int c = (i + round) % values.Length;
                        Use(c);
                        time[c, k] = Math.Min(time[c, k], BatchNs(ops[k], iters[c]));
                    }
            }
            if (s.SnapGet == null) s.RawValue = keep;
            box.Cfg = keepCfg;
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
            // a batch long enough for the clock (100 ns ticks on Windows; a 16-word And is ~10 ns -
            // one or two calls read 0 and the batch size came out infinite)
            long n = 1;
            double per = BatchNs(f, n);
            while (per * n < 20000 && n < (1L << 30))
            {
                n *= 2;
                per = BatchNs(f, n);
            }
            return Math.Max(1L, (long)(targetNs / Math.Max(per, 0.1)));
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
        private static List<object> Compute(List<(FullInt, FullInt)> pairs, SettingsSnapshot cfg)
        {
            var e = FullIntEngine.Instance;
            var f = new List<object>();
            foreach (var (a, b) in pairs)
            {
                FullInt ab = e.mult(a, b, cfg), x = ab + a;
                f.Add(ab);
                f.Add(e.mult(a, a, cfg));
                f.Add(e.div(x, b, cfg));
                f.Add(e.mod(x, b, cfg));
                f.Add(e.div(a, b, cfg));
                string t = e.ToDecString(ab, cfg);
                f.Add(t);
                f.Add(e.ToFullInt(t, cfg));
            }
            return f;
        }

        private static bool Same(List<object> x, List<object> y) => x.Count == y.Count && x.Zip(y, (a, b) => a.Equals(b)).All(e => e);
    }
}
