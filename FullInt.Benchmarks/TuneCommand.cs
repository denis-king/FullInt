using System.Diagnostics;

namespace FullNumerics.Benchmarks
{
    /// <summary>
    /// tune [--quick] [--only kara,toom3,...] [--cpu K] [--out file] [--no-save]: FullIntTuning.TryTune
    /// on this machine, pinned to one core (default: FullIntTuning.StrongCore - the big core, the
    /// P-core) at high priority, then the profile written (its other
    /// sections, C++'s, kept). The library takes it through FullIntTuning.TryLoad or FULLINT_PROFILE.
    /// </summary>
    public static class TuneCommand
    {
        public static int Run(string[] args)
        {
            var options = new FullIntTuneOptions { Log = Console.WriteLine };
            string output = "fullint.profile";
            bool save = true;
            int cpu = -1;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--quick") options.Quick = true;
                else if (args[i] == "--no-save") save = false;
                else if (args[i] == "--out" && i + 1 < args.Length) output = args[++i];
                else if (args[i] == "--cpu" && i + 1 < args.Length) cpu = int.Parse(args[++i]);
                else if (args[i] == "--only" && i + 1 < args.Length)
                {
                    var names = args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries);
                    foreach (var n in names)
                        if (FullIntTuning.Find(n) == null)
                        {
                            Console.WriteLine($"--only: unknown setting '{n}'");
                            return 2;
                        }
                    options.Only = names;
                }
                else
                {
                    Console.WriteLine("usage: tune [--quick] [--only kara,toom3,...] [--cpu K] [--out file] [--no-save]");
                    return 2;
                }
            }
            if (cpu < 0) cpu = FullIntTuning.StrongCore();
            try
            {
                var proc = Process.GetCurrentProcess();
                proc.PriorityClass = ProcessPriorityClass.High;
                if (cpu >= 0 && cpu < 64)
                {
                    proc.ProcessorAffinity = (nint)(1L << cpu);
                    Console.WriteLine($"pinned to core {cpu}");
                }
                Thread.CurrentThread.Priority = ThreadPriority.Highest;
            }
            catch { /* best effort (macOS: no affinity) */ }

            var sw = Stopwatch.StartNew();
            if (!FullIntTuning.TryTune(options, out string? error))
            {
                Console.WriteLine("FAILED: " + error);
                return 1;
            }
            Console.WriteLine();
            Console.WriteLine($"{sw.Elapsed.TotalSeconds:F0} s");
            Console.Write(FullIntTuning.ToText());
            if (save)
            {
                if (!FullIntTuning.TrySave(output, out error))
                {
                    Console.WriteLine("not saved: " + error);
                    return 1;
                }
                Console.WriteLine($"saved: {output} (use: FULLINT_PROFILE={output}, or FullIntTuning.TryLoad)");
            }
            return 0;
        }
    }
}
