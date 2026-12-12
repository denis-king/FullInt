using System;

namespace FullNumerics
{
    /// <summary>
    /// A native core with kernel versions to choose from at its dispatch points (FullIntCoreNative64,
    /// FullIntCoreNative32). The cores without (managed, ARMv7) take the settings and change nothing.
    /// </summary>
    internal interface IKernelChoice
    {
        /// <summary>The versions this CPU can run at the group's dispatch points (auto aside; fewer
        /// than two: nothing to choose).</summary>
        int[] KernelOptions(int group);

        /// <summary>The version auto stands for: the rule by cpuid the core has always used.</summary>
        int KernelAuto(int group);

        /// <summary>Switches the group's dispatch points to a version from <see cref="KernelOptions"/>.</summary>
        void SetKernel(int group, int version);
    }

    /// <summary>
    /// The kernel version at each dispatch point, as tuning settings (C++: KernelChoice in
    /// Tuning.cpp): kmul (Mult, Sqr, MulLo), klogic (And / Or / Xor, Shl / Shr, Compare), kdiv (the
    /// long divisions, their quotient alone, the division by a word), ktodec (ToString's kernel).
    /// auto: the rule by cpuid as before. A version the CPU cannot run is refused (an illegal
    /// instruction otherwise), so is any but baseline under FULLINT_CPU=baseline.
    /// </summary>
    internal static class KernelChoice
    {
        public const int Auto = 0, Baseline = 1, Adx = 2, Avx2 = 3, Sse2 = 4, Recip = 5, Lean = 6;

        /// <summary>The names in the profile, by value.</summary>
        public static readonly string[] Names = { "auto", "baseline", "adx", "avx2", "sse2", "recip", "lean" };

        public const int Mul = 0, Logic = 1, Div = 2, ToDec = 3;

        private static readonly int[] _values = new int[4];

        private static IKernelChoice? Core => FullIntEngine.Core as IKernelChoice;

        public static int Get(int group) => _values[group];

        /// <summary>Sets the group (no check: the tuner and tests; the public path is <see cref="Check"/> first).</summary>
        public static void Set(int group, int value)
        {
            _values[group] = value;
            var core = Core;
            if (core == null) return;
            int v = value == Auto ? core.KernelAuto(group) : value;
            if (Array.IndexOf(core.KernelOptions(group), v) >= 0) core.SetKernel(group, v);
        }

        /// <summary>Null when the value can be set here, else why not.</summary>
        public static string? Check(int group, int value)
        {
            var core = Core;
            if (value == Auto || core == null) return null;
            int[] options = core.KernelOptions(group);
            if (options.Length == 0 || Array.IndexOf(options, value) >= 0) return null;
            return $"'{Names[value]}' is not available on this CPU (here: auto, {string.Join(", ", Array.ConvertAll(options, o => Names[o]))})";
        }

        /// <summary>The concrete versions to choose from (the tuner): none when fewer than two.</summary>
        public static int[] Options(int group)
        {
            var o = Core?.KernelOptions(group) ?? Array.Empty<int>();
            return o.Length < 2 ? Array.Empty<int>() : o;
        }

        /// <summary>What the group runs now: auto resolved.</summary>
        public static int Resolved(int group)
        {
            int v = _values[group];
            return v != Auto ? v : Core?.KernelAuto(group) ?? Baseline;
        }
    }
}
