using System;
using System.Linq;
using BenchmarkDotNet.Running;

namespace FullNumerics.Prototype
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            string mode = args.Length > 0 ? args[0] : "check";
            switch (mode)
            {
                case "check":
                    return Checks.Run(args.Length > 1 ? int.Parse(args[1]) : 20000);
#if NET
                case "mpdec":
                    return MpdecChecks.Run(args.Length > 1 ? int.Parse(args[1]) : 3000);
#endif
                case "vectors":
                    return VectorChecks.Run(args.Length > 1 ? args[1] : System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "vectors"));
                case "quick":
                    return QuickTimer.Run();
                case "disasm":
                {
                    // run under DOTNET_JitDisasm to see the code of the hot loops
                    var b = new CompactVsDecimal();
                    b.Setup();
                    for (int i = 0; i < 200; i++)
                    {
                        b.Decimal_Add(); b.Proto_Add(); b.B96_Add();
                        b.Decimal_Mul(); b.Proto_Mul(); b.B96_Mul();
                        b.X_B96_AddNI(); b.X_E16_Mul();
                    }
                    return 0;
                }
                case "bench":
                    BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args.Skip(1).ToArray());
                    return 0;
                default:
                    Console.WriteLine("usage: check [count] | mpdec [count] (net8) | bench [BenchmarkDotNet args]");
                    return 2;
            }
        }
    }
}
