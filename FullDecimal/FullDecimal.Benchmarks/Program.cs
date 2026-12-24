using System;
using System.Linq;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;

namespace FullNumerics.DecimalBenchmarks
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            string mode = args.Length > 0 ? args[0] : "quick";
            if (mode == "quick") return Quick.Run(args.Skip(1).ToArray());
            if (mode == "bdn")
            {
                BenchmarkRunner.Run<CaseBenchmarks>(args: args.Skip(1).ToArray());
                return 0;
            }
            Console.Error.WriteLine("usage: quick [filter...] | bdn [BenchmarkDotNet args]");
            return 2;
        }
    }

    /// <summary>BenchmarkDotNet over the same cases (one delegate call each, the same for every library).</summary>
    [MemoryDiagnoser]
    public class CaseBenchmarks
    {
        private Case[] _cases = Array.Empty<Case>();
        private Action _run = () => { };

        public static System.Collections.Generic.IEnumerable<string> Names() => Cases.All().Select(c => c.ToString());

        [ParamsSource(nameof(Names))]
        public string Name = "";

        [GlobalSetup]
        public void Setup()
        {
            _cases = Cases.All().ToArray();
            _run = _cases.First(c => c.ToString() == Name).Run;
        }

        [Benchmark]
        public void Run() => _run();
    }
}
