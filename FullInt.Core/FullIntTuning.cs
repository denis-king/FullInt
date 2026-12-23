using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FullNumerics
{
    /// <summary>One tunable setting by name: a threshold between algorithms, or a kernel version.</summary>
    public sealed class FullIntSetting
    {
        private readonly Func<int> _get;
        private readonly Action<int> _set;
        private readonly Func<int, string?>? _check;
        private readonly string[]? _names;

        // a threshold: its field in a snapshot (the tuner's own, or the published one for get / set)
        internal readonly Func<SettingsSnapshot, int>? SnapGet;
        internal readonly Action<SettingsSnapshot, int>? SnapSet;

        internal FullIntSetting(string name, Func<SettingsSnapshot, int> get, Action<SettingsSnapshot, int> set, int min, int max, string about)
            : this(name, () => get(SettingsSnapshot.Current), v => SettingsSnapshot.Set(s => set(s, v)), min, max, about)
        {
            SnapGet = get;
            SnapSet = set;
        }

        internal FullIntSetting(string name, Func<int> get, Action<int> set, int min, int max, string about,
            string[]? names = null, Func<int, string?>? check = null)
        {
            Name = name;
            _get = get;
            _set = set;
            Min = min;
            Max = max;
            About = about;
            _names = names;
            _check = check;
        }

        /// <summary>A kernel version's names by value (index): "auto", "baseline", "adx" ...;
        /// null for a threshold. The profile writes the name; the name or the number loads.</summary>
        public IReadOnlyList<string>? ValueNames => _names;

        /// <summary>The value as the profile writes it: the number, or the version's name.</summary>
        public string Format(int value) =>
            _names != null && value >= 0 && value < _names.Length ? _names[value] : value.ToString(CultureInfo.InvariantCulture);

        /// <summary>The value from the profile's text (a number or a version's name); false if neither.</summary>
        public bool TryParseValue(string text, out int value)
        {
            if (_names != null)
            {
                int i = Array.IndexOf(_names, text.Trim());
                if (i >= 0)
                {
                    value = i;
                    return true;
                }
            }
            return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>Null when the value can be set (in range and, for a kernel version, available on
        /// this CPU), else why not.</summary>
        public string? Check(int value)
        {
            if (value < Min || value > Max) return $"out of range {Format(Min)}..{Format(Max)}";
            return _check?.Invoke(value);
        }

        /// <summary>The name, as in the profile.</summary>
        public string Name { get; }

        /// <summary>The smallest accepted value.</summary>
        public int Min { get; }

        /// <summary>The largest accepted value.</summary>
        public int Max { get; }

        /// <summary>What the setting decides.</summary>
        public string About { get; }

        /// <summary>The value without the range check or FULLINT_PROFILE (tests: save and restore).</summary>
        internal int RawValue
        {
            get => _get();
            set => _set(value);
        }

        /// <summary>The current value. Setting it outside [Min, Max] throws.</summary>
        public int Value
        {
            get
            {
                FullIntTuning.ApplyStartup();
                return _get();
            }
            set
            {
                if (value < Min || value > Max)
                    throw new ArgumentOutOfRangeException(nameof(value), value, $"{Name}: {Format(Min)}..{Format(Max)}");
                FullIntTuning.ApplyStartup();
                string? why = _check?.Invoke(value);
                if (why != null) throw new ArgumentException($"{Name}: {why}", nameof(value));
                _set(value);
            }
        }
    }

    /// <summary>
    /// The tunable settings of the library (the thresholds between algorithms) by name, and the
    /// tuning profile: a text file with the values measured on one CPU.
    /// </summary>
    /// <remarks>
    /// The built-in defaults are chosen by architecture and core type; a profile replaces them only
    /// when asked: <see cref="TryLoad"/>, or <c>FULLINT_PROFILE=&lt;path&gt;</c> in the environment,
    /// applied before the first operation. <c>FULLINT_PROFILE=auto</c> (or <c>auto:&lt;path&gt;</c>):
    /// the profile of this CPU is loaded from <see cref="DefaultProfilePath"/> (or the path) when
    /// the assembly is first used; when there is none, this CPU is tuned then and there (about
    /// 20 s, once per machine; the other threads that use the library meanwhile wait) and the
    /// profile saved (<see cref="TryEnsureProfile"/>). Instead of the environment, the app's
    /// project can set it: <c>&lt;FullIntProfile&gt;auto&lt;/FullIntProfile&gt;</c> goes to the
    /// app's runtimeconfig.json (FullInt.Profile), where it can also be changed after deployment;
    /// the environment wins. The library never reads a file on its own.
    ///
    /// The format, shared with the C++ library (fullnumerics::Tuning; each library takes its own
    /// section, a save keeps the others):
    /// <code>
    /// # comments
    /// cpu = AMD Ryzen 7 7730U with Radeon Graphics
    ///
    /// [net-x64]
    /// kara = 64
    ///
    /// [cpp-x64]
    /// kara = 24
    /// </code>
    /// The cpu line must match this CPU (<see cref="CpuId"/>): a profile from another CPU is refused
    /// as a whole. Unknown names in the own section (a newer library's) are skipped; a value out of
    /// range refuses the profile as a whole, before anything is changed.
    /// Changing settings is not thread-safe: do it before the threads that compute start.
    /// </remarks>
    public static partial class FullIntTuning
    {
        // the upper bound, "from this size": never reached in practice (2^24 words: 1 GiB numbers),
        // and twice it plus a scratch margin still fits an int (Burnikel-Ziegler sizes 2·threshold)
        private const int Never = 1 << 24;

        // ToString's short path keeps its digits and a copy of the words on the stack (about 42 bytes a word)
        private const int ShortWordsMax = 128;

        private static FullIntSetting Snap(string name, Func<SettingsSnapshot, int> get, Action<SettingsSnapshot, int> set, int min, int max, string about) =>
            new(name, get, set, min, max, about);

        private static FullIntSetting Kernel(string name, int group, string about) =>
            new(name, () => KernelChoice.Get(group), v => KernelChoice.Set(group, v), 0, KernelChoice.Names.Length - 1, about,
                KernelChoice.Names, v => KernelChoice.Check(group, v));

        private static readonly FullIntSetting[] _settings =
        {
            // the kernel versions first: the thresholds below are measured on them
            Kernel("kmul", KernelChoice.Mul, "Mult, Sqr, MulLo kernels: auto, baseline, adx (BMI2 + ADX)"),
            Kernel("klogic", KernelChoice.Logic, "And / Or / Xor, Shl / Shr, Compare kernels: auto, baseline, avx2 (x64), sse2 (x86)"),
            Kernel("kdiv", KernelChoice.Div, "the long divisions' kernels: auto, baseline, recip, adx (x64: recip on mulx from 16 words), lean (ARM64)"),
            Kernel("ktodec", KernelChoice.ToDec, "ToString's kernel: auto, baseline, recip"),
            Snap("kara", s => s.Kara, (s, v) => s.Kara = v, 2, Never, "Karatsuba from this many words (the shorter operand)"),
            Snap("toom3", s => s.Toom3, (s, v) => s.Toom3 = v, 3, Never, "Toom-3 from this many words"),
            Snap("toom4", s => s.Toom4, (s, v) => s.Toom4 = v, 4, Never, "Toom-4 from this many words"),
            Snap("toom6", s => s.Toom6, (s, v) => s.Toom6 = v, 6, Never, "Toom-6 from this many words"),
            Snap("ntt", s => s.Ntt, (s, v) => s.Ntt = v, 8, Never, "the NTT product from this many words"),
            Snap("fft", s => s.Fft, (s, v) => s.Fft = v, 8, Never, "the FFT product from this many words"),
            Snap("sqr", s => s.Sqr, (s, v) => s.Sqr = v, 4, Never, "a Karatsuba square level from this many words (below: the square kernel)"),
            Snap("mullo", s => s.MulLo, (s, v) => s.MulLo = v, 4, Never, "the short (low half) product splits from this many words"),
            Snap("mullofull", s => s.MulLoFull, (s, v) => s.MulLoFull = v, 0, Never, "the short (low half) product is the full one from this many words, with the NTT kernels (0: never)"),
            Snap("bz", s => s.Bz, (s, v) => s.Bz = v, 2, Never, "Burnikel-Ziegler blocks below this many words go to the kernel division"),
            Snap("bzquotient", s => s.BzQuotient, (s, v) => s.BzQuotient = v, 4, Never, "a / b by the Burnikel-Ziegler quotient from this many divisor words"),
            Snap("bzsplit", s => s.BzSplit, (s, v) => s.BzSplit = v, 2, Never, "the Burnikel-Ziegler quotient splits from this many quotient words"),
            Snap("newton", s => s.Newton, (s, v) => s.Newton = v, 8, Never, "Newton division from this many words of divisor and quotient"),
            Snap("newtonlong", s => s.NewtonLong, (s, v) => s.NewtonLong = v, 8, Never, "Newton division from this many divisor words for a long quotient"),
            Snap("cyclic", s => s.Cyclic, (s, v) => s.Cyclic = v, 8, Never, "products modulo b^m - 1 through the cyclic transforms from this many words"),
            Snap("inversebase", s => s.InverseBase, (s, v) => s.InverseBase = v, 2, Never, "Newton reciprocals of at most this many words are one division"),
            Snap("split", s => s.Split, (s, v) => s.Split = v, 0, 3, "Newton quotient blocks per divisor length (0: automatic)"),
            Snap("split3below", s => s.Split3Below, (s, v) => s.Split3Below = v, 0, Never, "the automatic split: three blocks below this many divisor words (0: never)"),
            Snap("split3above", s => s.Split3Above, (s, v) => s.Split3Above = v, 0, Never, "the automatic split: three blocks where the divisor is above a power of two by at most this percent of it (0: never)"),
            Snap("splitfrom", s => s.SplitFrom, (s, v) => s.SplitFrom = v, 0, Never, "the automatic split halves the blocks from this many divisor words"),
            Snap("share", s => s.Share, (s, v) => s.Share = v, 0, Never, "from this many full quotient blocks the shared factors' transforms made once (0: never)"),
            Snap("tostring", s => s.ToStr, (s, v) => s.ToStr = v, 2, Never, "ToString: below this many words the kernel"),
            Snap("parse", s => s.Parse, (s, v) => s.Parse = v, 20, Never, "Parse: below this many digits the kernel"),
            Snap("prepared", s => s.Prepared, (s, v) => s.Prepared = v, 2, Never, "ToString divides by prepared reciprocals of the powers from this many words"),
            Snap("fraction", s => s.Fraction, (s, v) => s.Fraction = v, 1, Never, "ToString leaves by the fraction method from this many words"),
            Snap("shortwords", s => s.ShortWords, (s, v) => s.ShortWords = v, 0, ShortWordsMax, "ToString up to this many words in C#, without a native call (at most 128: it works on the stack)"),
        };

        private static readonly Lazy<string> _cpuId = new(DetectCpuId);
        private static string? _environmentError;
        private static bool _environmentApplied;
        private static bool _environmentTuned;
        private static readonly object _environmentLock = new();

        /// <summary>Every setting, in the profile's order.</summary>
        public static IReadOnlyList<FullIntSetting> Settings => _settings;

        /// <summary>The setting of that name, or null.</summary>
        public static FullIntSetting? Find(string name)
        {
            foreach (var s in _settings)
                if (s.Name == name) return s;
            return null;
        }

        /// <summary>
        /// The CPU's model as the profile names it: the brand string on x86 / x64 and macOS,
        /// "ARM &lt;implementer&gt;:&lt;part&gt;[,...]" from /proc/cpuinfo on Linux ARM; "unknown" otherwise.
        /// </summary>
        public static string CpuId => _cpuId.Value;

        /// <summary>
        /// The core to pin a measurement to: the strongest the OS reports among the cores this process
        /// may run on (Windows: the efficiency class - P-cores; Linux / Android: cpu_capacity, or else
        /// cpuinfo_max_freq - the big core, the P-core, the preferred core); among equals core 2, if
        /// allowed, otherwise the last of them. -1 where there is no affinity (macOS) or no answer
        /// (C++: Tuning::StrongCore).
        /// </summary>
        public static int StrongCore()
        {
            long mask;
            try { mask = (long)System.Diagnostics.Process.GetCurrentProcess().ProcessorAffinity; }
            catch { return -1; }   // (macOS: not supported)
            if (mask == 0) return -1;
            bool windows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
            long[] efficiency = windows ? WindowsEfficiency() : new long[64];
            int pick = -1;
            long best = long.MinValue;
            for (int i = 0; i < 64; i++)
            {
                if (((mask >> i) & 1) == 0) continue;
                long r = windows ? efficiency[i] : SysCpuNumber(i, "cpu_capacity");   // ARM's big.LITTLE: the scheduler's own rank
                if (!windows && r < 0) r = SysCpuNumber(i, "cpufreq/cpuinfo_max_freq");   // elsewhere: the top clock
                if (r > best) { best = r; pick = i; }
                else if (r == best && pick != 2) pick = i;   // among equals core 2, otherwise the last
            }
            return pick;
        }

        /// <summary>
        /// Tunes the thresholds on a background thread while the application goes on computing:
        /// the tuner times its operations on its own copy of the settings, so the other threads
        /// never see a value being tried, and when it is done the tuned values replace the current
        /// ones at once - an operation already running finishes on the old settings, the next one
        /// starts on the new. The thread is pinned to <see cref="StrongCore"/> at normal priority;
        /// the application's own work on that core makes the timings noisier than
        /// <see cref="TryTune"/>'s. The kernel versions are left as they are (they switch the
        /// dispatch of every thread: only <see cref="TryTune"/> tries them). About a minute (Quick:
        /// about 20 s). With <paramref name="savePath"/>, the profile is saved there afterwards.
        /// </summary>
        /// <returns>True when the tuned values were applied (and saved); false on a failure, the
        /// settings then unchanged (<see cref="FullIntTuneOptions.Log"/> gets the reason).</returns>
        public static Task<bool> TuneInBackground(FullIntTuneOptions? options = null, string? savePath = null)
        {
            options ??= new FullIntTuneOptions();
            var done = new TaskCompletionSource<bool>();
            var thread = new Thread(() =>
            {
                try
                {
                    bool ok;
                    string? error;
                    using (PinCurrentThread(StrongCore(), highPriority: false))
                        ok = Tune(options, background: true, out error);
                    if (ok && savePath != null) ok = TrySave(savePath, out error);
                    if (!ok) options.Log?.Invoke("tuning in the background failed: " + error);
                    done.SetResult(ok);
                }
                catch (Exception e)
                {
                    done.SetException(e);
                }
            })
            { IsBackground = true, Name = "FullInt tuning" };
            thread.Start();
            return done.Task;
        }

        /// <summary>
        /// First-run tuning in the background: a profile of this CPU with this library's section at
        /// <paramref name="path"/> is loaded at once (the task completes with false: nothing tuned);
        /// otherwise the defaults stay in force while <see cref="TuneInBackground"/> tunes, applies
        /// and saves there (a profile of another CPU replaced, another library's section of this
        /// CPU kept). The task: whether it tuned.
        /// </summary>
        public static Task<bool> EnsureProfileInBackground(string path, FullIntTuneOptions? options = null)
        {
            if (TryLoadIfThisCpu(path, out bool replace, out string? error)) return Task.FromResult(false);
            if (error != null)
            {
                options?.Log?.Invoke(error);
                return Task.FromResult(false);
            }
            if (!replace) return TuneInBackground(options, path);
            return TuneInBackground(options).ContinueWith(t =>
            {
                if (!t.Result) return false;
                try { File.WriteAllText(path, ToText()); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    options?.Log?.Invoke(path + ": cannot write the file: " + e.Message);
                    return false;
                }
                return true;
            }, TaskScheduler.Default);
        }

        // the profile at path loaded when it is this CPU's with this library's section (true);
        // otherwise replace: it is another CPU's (to be written anew), error: unreadable or broken
        private static bool TryLoadIfThisCpu(string path, out bool replace, out string? error)
        {
            replace = false;
            error = null;
            string? old = null;
            try { if (File.Exists(path)) old = File.ReadAllText(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                error = path + ": cannot read the file: " + e.Message;
                return false;
            }
            if (string.IsNullOrEmpty(old)) return false;
            if (!TryParse(old!, out var parsed, out string? why))
            {
                error = path + ": " + why;
                return false;
            }
            if (!SameCpu(parsed.Cpu, out _))
            {
                replace = true;
                return false;
            }
            foreach (var (name, values) in parsed.Sections)
                if (name == Section && OfThisVersion(values))   // another version's: tuned again
                {
                    if (TryLoadText(old!, out why)) return true;
                    error = path + ": " + why;
                    return false;
                }
            return false;
        }

        /// <summary>
        /// First-run tuning, synchronous. A profile of this CPU with this library's section at
        /// <paramref name="path"/> is loaded. Otherwise (no file, a profile of another CPU, or one
        /// without this section) <see cref="TryTune"/> runs on the calling thread - pinned to
        /// <see cref="StrongCore"/> at high priority meanwhile, the thread's affinity and priority
        /// restored after - and the values are saved there (a profile of another CPU is replaced,
        /// another library's section of this CPU kept). About a minute (Quick: about 20 s). Call it
        /// before the threads that compute start: the tuner changes the settings as it measures
        /// (C++: Tuning::EnsureProfile).
        /// </summary>
        /// <param name="path">The profile.</param>
        /// <param name="options">The tuner's options (null: the defaults).</param>
        /// <param name="tuned">Whether it tuned.</param>
        /// <param name="error">Why it failed, or null.</param>
        /// <returns>False (and the reason): a broken profile or a refused value (nothing changed,
        /// nothing tuned), the tuner failing (the old values restored), or the file unwritable (the
        /// tuned values stay applied).</returns>
        public static bool TryEnsureProfile(string path, FullIntTuneOptions? options, out bool tuned, out string? error)
        {
            tuned = false;
            if (TryLoadIfThisCpu(path, out bool replace, out error)) return true;
            if (error != null) return false;
            using (PinCurrentThread(StrongCore()))
                if (!TryTune(options, out error)) return false;
            tuned = true;
            if (!replace) return TrySave(path, out error);
            try { File.WriteAllText(path, ToText()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                error = path + ": cannot write the file: " + e.Message;
                return false;
            }
            error = null;
            return true;
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentThread();

        [DllImport("kernel32.dll")]
        private static extern UIntPtr SetThreadAffinityMask(IntPtr thread, UIntPtr mask);

        [DllImport("libc", EntryPoint = "sched_getaffinity", SetLastError = true)]
        private static extern int SchedGetAffinity(int pid, IntPtr size, ulong[] mask);

        [DllImport("libc", EntryPoint = "sched_setaffinity", SetLastError = true)]
        private static extern int SchedSetAffinity(int pid, IntPtr size, ulong[] mask);

        // the calling thread on one core at high priority until disposed; the affinity and priority
        // back then (Windows: SetThreadAffinityMask; Linux / Android: sched_setaffinity of this thread)
        private static IDisposable PinCurrentThread(int core, bool highPriority = true)
        {
            var thread = Thread.CurrentThread;
            var oldPriority = thread.Priority;
            if (highPriority)
                try { thread.Priority = ThreadPriority.Highest; } catch { /* best effort */ }
            Thread.BeginThreadAffinity();
            Action restore = () => { };
            try
            {
                if (core >= 0 && core < 64)
                {
                    if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    {
                        UIntPtr old = SetThreadAffinityMask(GetCurrentThread(), (UIntPtr)(1UL << core));
                        if (old != UIntPtr.Zero) restore = () => SetThreadAffinityMask(GetCurrentThread(), old);
                    }
                    else if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                    {
                        var old = new ulong[16];   // 1024 cores
                        var size = (IntPtr)(old.Length * 8);
                        if (SchedGetAffinity(0, size, old) == 0)
                        {
                            var one = new ulong[16];
                            one[0] = 1UL << core;
                            if (SchedSetAffinity(0, size, one) == 0) restore = () => SchedSetAffinity(0, size, old);
                        }
                    }
                }
            }
            catch { /* no affinity here: unpinned */ }
            return new Restore(() =>
            {
                try { restore(); } catch { }
                Thread.EndThreadAffinity();
                try { thread.Priority = oldPriority; } catch { }
            });
        }

        private sealed class Restore : IDisposable
        {
            private Action? _action;
            public Restore(Action action) => _action = action;
            public void Dispose()
            {
                _action?.Invoke();
                _action = null;
            }
        }

        private static long SysCpuNumber(int cpu, string file)
        {
            try
            {
                string text = File.ReadAllText($"/sys/devices/system/cpu/cpu{cpu}/{file}").Trim();
                return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : -1;
            }
            catch { return -1; }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref int bytes);

        // the efficiency class of each logical processor of group 0 (RelationProcessorCore records:
        // Relationship, Size, then PROCESSOR_RELATIONSHIP - Flags, EfficiencyClass, 20 reserved bytes,
        // GroupCount, and from offset 32 the GROUP_AFFINITY array: a pointer-sized mask, the group, 3 reserved)
        private static long[] WindowsEfficiency()
        {
            var classes = new long[64];
            try
            {
                int bytes = 0;
                GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref bytes);
                if (bytes <= 0) return classes;
                IntPtr buffer = Marshal.AllocHGlobal(bytes);
                try
                {
                    if (!GetLogicalProcessorInformationEx(0, buffer, ref bytes)) return classes;
                    int groupSize = IntPtr.Size == 8 ? 16 : 12;
                    for (int at = 0; at + 32 <= bytes;)
                    {
                        int size = Marshal.ReadInt32(buffer, at + 4);
                        if (size <= 0) break;
                        int efficiency = Marshal.ReadByte(buffer, at + 9);
                        int groups = Marshal.ReadInt16(buffer, at + 30);
                        for (int g = 0; g < groups; g++)
                        {
                            int ga = at + 32 + g * groupSize;
                            long m = IntPtr.Size == 8 ? Marshal.ReadInt64(buffer, ga) : (uint)Marshal.ReadInt32(buffer, ga);
                            if (Marshal.ReadInt16(buffer, ga + IntPtr.Size) != 0) continue;
                            for (int i = 0; i < 64; i++)
                                if (((m >> i) & 1) != 0) classes[i] = efficiency;
                        }
                        at += size;
                    }
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            catch { /* no answer: all alike */ }
            return classes;
        }

        private static readonly Lazy<string> _family = new(DetectFamily);

        /// <summary>
        /// The CPU's family by cpuid (x86 / x64, .NET 5+): "zen1" .. "zen5" (AMD), "intel"; "" otherwise.
        /// A family with values of its own in the built-in table gets them at start-up, over the
        /// architecture's defaults and under FULLINT_PROFILE (C++: Tuning::Family).
        /// </summary>
        public static string CpuFamily => _family.Value;

        // Values of a CPU family over the architecture's defaults (C++: familyValues in Tuning.cpp),
        // from the tuner on several machines of it (docs/TUNING.md); no family has its own yet.
        private static readonly (string Family, string Section, string Text)[] _familyValues = { };

        private static string DetectFamily()
        {
#if NET5_0_OR_GREATER
            if (!System.Runtime.Intrinsics.X86.X86Base.IsSupported) return "";
            var (_, b, c, d) = System.Runtime.Intrinsics.X86.X86Base.CpuId(0, 0);
            var vendor = new byte[12];
            BitConverter.GetBytes(b).CopyTo(vendor, 0);
            BitConverter.GetBytes(d).CopyTo(vendor, 4);
            BitConverter.GetBytes(c).CopyTo(vendor, 8);
            string v = Encoding.ASCII.GetString(vendor);
            uint a = (uint)System.Runtime.Intrinsics.X86.X86Base.CpuId(1, 0).Eax;
            uint family = (a >> 8) & 0xF, model = (a >> 4) & 0xF;
            if (family == 0xF) family += (a >> 20) & 0xFF;
            if (family == 0xF || family == 0x6) model |= ((a >> 16) & 0xF) << 4;
            if (v == "AuthenticAMD")
            {
                if (family == 0x17) return model >= 0x30 ? "zen2" : "zen1";
                if (family == 0x19)
                    return model is >= 0x10 and <= 0x1F or >= 0x60 and <= 0x7F or >= 0xA0 and <= 0xAF ? "zen4" : "zen3";
                return family == 0x1A ? "zen5" : "";
            }
            return v == "GenuineIntel" ? "intel" : "";
#else
            return "";
#endif
        }

        private static void ApplyFamilyValues()
        {
            string family = CpuFamily;
            if (family.Length == 0) return;
            foreach (var (f, section, text) in _familyValues)
                if (f == family && section == Section) TryLoadText("[" + section + "]\n" + text, out _);
        }

        /// <summary>This library's section of the profile: net-x64, net-x86, net-arm64, net-arm32 (net-other otherwise).</summary>
        public static string Section => RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "net-x64",
            Architecture.X86 => "net-x86",
            Architecture.Arm64 => "net-arm64",
            Architecture.Arm => "net-arm32",
            _ => "net-other",
        };

        /// <summary>FULLINT_PROFILE=auto[:path]: true when this start-up tuned the CPU and saved the profile.</summary>
        public static bool EnvironmentTuned
        {
            get
            {
                ApplyStartup();
                return _environmentTuned;
            }
        }

        /// <summary>
        /// Where FULLINT_PROFILE=auto keeps the profile: Windows %LOCALAPPDATA%\FullInt\fullint.profile,
        /// macOS ~/Library/Caches/FullInt/fullint.profile, Linux $XDG_CACHE_HOME/fullint/fullint.profile
        /// or ~/.cache/fullint/fullint.profile - the C++ library's file too, each library its own
        /// section; iOS, Android: the app's local data folder. Null when there is no such place.
        /// </summary>
        public static string? DefaultProfilePath()
        {
            static string? Env(string name)
            {
                string? v = Environment.GetEnvironmentVariable(name);
                return string.IsNullOrEmpty(v) ? null : v;
            }
            string? dir;
#if NET5_0_OR_GREATER
            if (OperatingSystem.IsIOS() || OperatingSystem.IsTvOS() || OperatingSystem.IsMacCatalyst()
                || OperatingSystem.IsAndroid() || OperatingSystem.IsBrowser())
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                dir = local.Length == 0 ? null : Path.Combine(local, "FullInt");
            }
            else
#endif
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                string? local = Env("LOCALAPPDATA");
                dir = local == null ? null : Path.Combine(local, "FullInt");
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                string? home = Env("HOME");
                dir = home == null ? null : Path.Combine(home, "Library", "Caches", "FullInt");
            }
            else
            {
                string? cache = Env("XDG_CACHE_HOME"), home = Env("HOME");
                dir = cache != null ? Path.Combine(cache, "fullint") : home != null ? Path.Combine(home, ".cache", "fullint") : null;
            }
            return dir == null ? null : Path.Combine(dir, "fullint.profile");
        }

        /// <summary>FULLINT_PROFILE from the environment, else FullInt.Profile from the runtimeconfig; null if neither.</summary>
        internal static string? ProfileSetting()
        {
            string? v = Environment.GetEnvironmentVariable("FULLINT_PROFILE");
            if (string.IsNullOrEmpty(v)) v = AppContext.GetData("FullInt.Profile") as string;
            return string.IsNullOrEmpty(v) ? null : v;
        }

        /// <summary>auto or auto:&lt;path&gt;: true, and the path given (null for the default).</summary>
        internal static bool IsAuto(string? setting, out string? path) => IsMode(setting, "auto", out path);

        // background (or background:<path>): EnsureProfileInBackground at start-up
        internal static bool IsBackground(string? setting, out string? path) => IsMode(setting, "background", out path);

        private static bool IsMode(string? setting, string mode, out string? path)
        {
            path = null;
            if (setting == mode) return true;
            if (setting == null || !setting.StartsWith(mode + ":", StringComparison.Ordinal)) return false;
            path = setting.Substring(mode.Length + 1);
            if (path.Length == 0) path = null;
            return true;
        }

        /// <summary>
        /// FULLINT_PROFILE=background: the tuning running in the background (completes with whether
        /// it tuned: false when the profile was there and loaded, or on a failure - see
        /// <see cref="EnvironmentError"/>); null in the other modes.
        /// </summary>
        public static Task<bool>? EnvironmentTuning
        {
            get
            {
                ApplyStartup();
                return _environmentTuning;
            }
        }

        private static Task<bool>? _environmentTuning;

        /// <summary>
        /// The module initializer (ModuleStartup): with auto the start-up runs here, before anything
        /// of the assembly is used - the threads that touch it meanwhile wait for the initializer,
        /// so none computes while the tuner changes the settings. Otherwise nothing: the start-up
        /// stays lazy (FullIntEngine). Never throws (an initializer's exception would break the
        /// whole assembly): a failure goes to EnvironmentError.
        /// </summary>
        internal static void ApplyStartupIfAuto()
        {
            try
            {
                string? setting = ProfileSetting();
                if (IsAuto(setting, out _) || IsBackground(setting, out _)) ApplyStartup();
            }
            catch (Exception e)
            {
                _environmentError = "auto: " + e.Message;
            }
        }

        /// <summary>FULLINT_PROFILE: why it was refused (the path and the reason), or null when applied or not set.</summary>
        public static string? EnvironmentError
        {
            get
            {
                ApplyStartup();
                return _environmentError;
            }
        }

        /// <summary>
        /// Applies the profile's own section. False (and the reason): no file, another CPU, a value
        /// out of range, a broken line; nothing is changed then.
        /// </summary>
        public static bool TryLoad(string path, out string? error)
        {
            string text;
            try { text = File.ReadAllText(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                error = "cannot open the file: " + e.Message;
                return false;
            }
            return TryLoadText(text, out error);
        }

        /// <summary>The same as <see cref="TryLoad"/>, from the profile's text.</summary>
        public static bool TryLoadText(string text, out string? error)
        {
            ApplyStartup();
            if (!TryParse(text, out var parsed, out error)) return false;
            if (!SameCpu(parsed.Cpu, out error)) return false;
            // check everything first: nothing changes unless all of it applies
            var apply = new List<(FullIntSetting, int)>();
            foreach (var (name, values) in parsed.Sections)
            {
                if (name != Section) continue;
                foreach (var (key, value) in values)
                {
                    var s = Find(key);
                    if (s == null) continue;   // a newer library's setting
                    if (!s.TryParseValue(value, out int v))
                    {
                        error = $"[{name}] {key}: " + (s.ValueNames != null ? $"not a version's name: '{value}'" : $"not a number: '{value}'");
                        return false;
                    }
                    string? why = s.Check(v);
                    if (why != null)
                    {
                        error = $"[{name}] {key} = {value}: {why}";
                        return false;
                    }
                    apply.Add((s, v));
                }
            }
            // the thresholds as one new snapshot (a reader sees the whole profile or none of it); the kernel versions after
            SettingsSnapshot.Set(c =>
            {
                foreach (var (s, v) in apply)
                    if (s.SnapSet != null) s.SnapSet(c, v);
            });
            foreach (var (s, v) in apply)
                if (s.SnapSet == null) s.Value = v;
            error = null;
            return true;
        }

        /// <summary>The current values as a profile: the cpu line and this library's section.</summary>
        public static string ToText() => "# FullInt tuning profile\n" + IdLines() + "\n" + SectionText();

        // the cpu line, and the family for the reader (loading skips other top-level keys)
        private static string IdLines() => "cpu = " + CpuId + "\n" + (CpuFamily.Length > 0 ? "family = " + CpuFamily + "\n" : "");

        /// <summary>
        /// Writes the current values into the file's own section; the other sections are kept when
        /// the file is a profile of this CPU. False (and the reason): unwritable, or a profile of
        /// another CPU.
        /// </summary>
        public static bool TrySave(string path, out string? error)
        {
            string? old = null;
            try { if (File.Exists(path)) old = File.ReadAllText(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                error = "cannot read the file: " + e.Message;
                return false;
            }
            string output;
            if (!string.IsNullOrEmpty(old))
            {
                if (!TryParse(old!, out var parsed, out error)) return false;
                if (!SameCpu(parsed.Cpu, out error)) return false;
                // copy line by line, dropping the cpu line and the own section (rewritten below)
                var head = new StringBuilder();
                var rest = new StringBuilder();
                bool inOwn = false, inSection = false;
                foreach (string raw0 in old!.Split('\n'))
                {
                    string raw = raw0.TrimEnd('\r');
                    string line = StripComment(raw).Trim();
                    if (line.StartsWith("[", StringComparison.Ordinal))
                    {
                        inSection = true;
                        inOwn = line.Length >= 2 && line.Substring(1, line.Length - 2).Trim() == Section;
                    }
                    if (inOwn) continue;
                    if (!inSection)
                    {
                        int eq = line.IndexOf('=');
                        if (eq >= 0 && line.Substring(0, eq).Trim() is "cpu" or "family") continue;
                        head.Append(raw.Trim()).Append('\n');
                    }
                    else rest.Append(raw).Append('\n');
                }
                string h = TrimBlankLines(head.ToString());
                string r = TrimBlankLines(rest.ToString());
                if (h.Length == 0) h = "# FullInt tuning profile\n";
                output = h + IdLines() + "\n" + r + (r.Length == 0 ? "" : "\n") + SectionText();
            }
            else output = ToText();
            try { File.WriteAllText(path, output); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                error = "cannot write the file: " + e.Message;
                return false;
            }
            error = null;
            return true;
        }

        /// <summary>
        /// Once, before the first operation (FullIntEngine) or the first use of a setting through
        /// this class (so that an explicit change made later wins): the managed core's defaults
        /// when it is the core in use, then FULLINT_PROFILE.
        /// </summary>
        internal static void ApplyStartup()
        {
            if (_environmentApplied) return;
            lock (_environmentLock)
            {
                if (_environmentApplied) return;
                _environmentApplied = true;   // first: TryLoad below comes back here
                if (FullIntEngine.Core is FullIntCoreManaged && Environment.Is64BitProcess) ApplyManagedDefaults();
                else ApplyFamilyValues();   // (the native core's: the managed one's values are its own)
                string? setting = ProfileSetting();
                if (setting == null) return;
                bool background = IsBackground(setting, out string? path);
                if (background || IsAuto(setting, out path))
                {
                    string mode = background ? "background" : "auto";
                    path ??= DefaultProfilePath();
                    if (path == null)
                    {
                        _environmentError = mode + ": no place for the profile (no LOCALAPPDATA / HOME): give " + mode + ":<path>";
                        return;
                    }
                    string? dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        try { Directory.CreateDirectory(dir!); } catch { }   // (a failure shows as the save's)
                    }
                    var options = new FullIntTuneOptions { LargeCheck = false };   // the before / after report: nobody reads it here
                    if (background)
                    {
                        string where = path;
                        options.Log = line => { if (line.StartsWith("tuning in the background failed", StringComparison.Ordinal) || line.StartsWith(where, StringComparison.Ordinal)) _environmentError = line; };
                        _environmentTuning = EnsureProfileInBackground(path, options);
                        _environmentTuning.ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion && t.Result) _environmentTuned = true; }, TaskScheduler.Default);
                    }
                    else if (!TryEnsureProfile(path, options, out _environmentTuned, out string? why))
                        _environmentError = path + ": " + why;
                }
                else if (!TryLoad(setting, out string? error))
                    _environmentError = setting + ": " + error;
            }
        }

        /// <summary>
        /// The managed core (macOS, Windows ARM64, iOS, Android, ... - no native library) calls no
        /// native kernel: its basecases cost no call overhead, and the splitting algorithms pay off
        /// much earlier than the native core's thresholds assume. FullIntTuning.TryTune with
        /// FULLINT_FORCE_MANAGED=1, twice each, on quiet machines - Zen 3 (x64) and Neoverse-N1
        /// (ARM64) - and on GitHub's runners (Apple M1, Windows ARM64, Intel Mac), of the native
        /// defaults: squares 0.74-0.79, short products 0.78-0.82, Karatsuba 0.87 (x64: from 32;
        /// ARM64 wide cores: 16), a / b by Burnikel-Ziegler's quotient from 56-80 words 0.81-0.88,
        /// the fraction leaves to 24-48 words 0.83-0.97, Newton (no NTT here) from 5796 0.96-0.98,
        /// ToString's halves from 16 words on ARM64 (11-16) 0.97; later runs: Burnikel-Ziegler's leaves
        /// from 24 words, Toom-6 from 364.
        /// </summary>
        private static void ApplyManagedDefaults()
        {
            bool arm64 = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
            Karatsuba.Threshold = arm64 && !ArmCpu.Narrow ? 16 : 32;
            Karatsuba.SqrThreshold = 24;
            Karatsuba.MulLoThreshold = 24;
            BurnikelZiegler.QuotientFrom = 64;
            BurnikelZiegler.Threshold = 24;                      // N1 twice 0.95, M1, Intel Mac
            Karatsuba.Toom6Threshold = 364;                      // Intel Mac, Windows ARM64, M1
            DecimalConversion.ShortWords = arm64 ? 32 : DecimalConversion.ShortWords;   // the wide cores' 8 is the native core's
            NewtonDivision.Threshold = 5796;
            DecimalConversion.FractionFrom = 32;
            if (arm64) DecimalConversion.ToStringThreshold = 16;
        }

        private static string SectionText()
        {
            var sb = new StringBuilder();
            sb.Append('[').Append(Section).Append("]\n");
            sb.Append("version = ").Append(LibraryVersion).Append('\n');   // a section of another version is tuned again (TryEnsureProfile)
            foreach (var s in _settings)
                sb.Append(s.Name).Append(" = ").Append(s.Format(s.Value)).Append('\n');
            return sb.ToString();
        }

        /// <summary>
        /// This library's version, as a profile's section records it (1.0.0-preview.2): the
        /// first-run tuning (<see cref="TryEnsureProfile"/>, FULLINT_PROFILE=auto / background)
        /// tunes again when the section is another version's - the thresholds move with the
        /// algorithms. An explicit <see cref="TryLoad"/> takes any version.
        /// </summary>
        public static string LibraryVersion { get; } = ReadVersion();

        private static string ReadVersion()
        {
            var a = typeof(FullIntTuning).Assembly;
            string? v = null;
            foreach (var attr in a.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false))
                v = ((System.Reflection.AssemblyInformationalVersionAttribute)attr).InformationalVersion;
            v ??= a.GetName().Version?.ToString() ?? "unknown";
            int plus = v.IndexOf('+');   // the build metadata (the commit) is not the version
            return plus >= 0 ? v.Substring(0, plus) : v;
        }

        private static bool OfThisVersion(List<(string Key, string Value)> values)
        {
            foreach (var (key, value) in values)
                if (key == "version") return value == LibraryVersion;
            return false;   // (written before versions were: tuned again)
        }

        // one trailing newline, none before the text
        private static string TrimBlankLines(string s)
        {
            s = s.TrimStart('\n');
            while (s.EndsWith("\n\n", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 1);
            return s;
        }

        private static string StripComment(string line)
        {
            int hash = line.IndexOf('#');
            return hash < 0 ? line : line.Substring(0, hash);
        }

        private sealed class Parsed
        {
            public string Cpu = "";
            public readonly List<(string Name, List<(string Key, string Value)> Values)> Sections = new();
        }

        private static bool TryParse(string text, out Parsed parsed, out string? error)
        {
            parsed = new Parsed();
            error = null;
            int lineNo = 0;
            List<(string, string)>? section = null;
            foreach (string raw in text.Split('\n'))
            {
                lineNo++;
                string line = StripComment(raw).Trim();
                if (line.Length == 0) continue;
                if (line[0] == '[')
                {
                    if (line[line.Length - 1] != ']')
                    {
                        error = $"line {lineNo}: a section without ']'";
                        return false;
                    }
                    section = new List<(string, string)>();
                    parsed.Sections.Add((line.Substring(1, line.Length - 2).Trim(), section));
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq < 0)
                {
                    error = $"line {lineNo}: no '='";
                    return false;
                }
                string key = line.Substring(0, eq).Trim(), value = line.Substring(eq + 1).Trim();
                if (section == null)
                {
                    if (key == "cpu") parsed.Cpu = Normalize(value);   // other top-level keys: informational
                }
                else section.Add((key, value));
            }
            return true;
        }

        private static bool SameCpu(string profileCpu, out string? error)
        {
            string here = CpuId;
            error = null;
            if (profileCpu.Length == 0 || profileCpu == "unknown" || here == "unknown" || profileCpu == here) return true;
            error = $"the profile is for '{profileCpu}', this CPU is '{here}'";
            return false;
        }

        // one space between words, none at the ends (the brand strings pad with spaces)
        private static string Normalize(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '\0') break;
                if (char.IsWhiteSpace(c)) { if (sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' '); }
                else sb.Append(c);
            }
            if (sb.Length > 0 && sb[sb.Length - 1] == ' ') sb.Length--;
            return sb.ToString();
        }

        private static string DetectCpuId()
        {
            try
            {
                string id = RuntimeInformation.ProcessArchitecture switch
                {
                    Architecture.X64 or Architecture.X86 => X86Brand(),
                    Architecture.Arm64 or Architecture.Arm when RuntimeInformation.IsOSPlatform(OSPlatform.OSX) => MacBrand(),
                    Architecture.Arm64 or Architecture.Arm when RuntimeInformation.IsOSPlatform(OSPlatform.Linux) => LinuxArmParts(),
                    _ => "",
                };
                id = Normalize(id);
                return id.Length == 0 ? "unknown" : id;
            }
            catch (Exception)
            {
                return "unknown";   // no cpuid / registry / sysctl / procfs where expected
            }
        }

        private static string X86Brand()
        {
#if NET5_0_OR_GREATER
            if (System.Runtime.Intrinsics.X86.X86Base.IsSupported)
            {
                if ((uint)System.Runtime.Intrinsics.X86.X86Base.CpuId(unchecked((int)0x80000000), 0).Eax < 0x80000004u) return "";
                var bytes = new byte[48];
                for (int i = 0; i < 3; i++)
                {
                    var (a, b, c, d) = System.Runtime.Intrinsics.X86.X86Base.CpuId(unchecked((int)(0x80000002u + (uint)i)), 0);
                    BitConverter.GetBytes(a).CopyTo(bytes, 16 * i);
                    BitConverter.GetBytes(b).CopyTo(bytes, 16 * i + 4);
                    BitConverter.GetBytes(c).CopyTo(bytes, 16 * i + 8);
                    BitConverter.GetBytes(d).CopyTo(bytes, 16 * i + 12);
                }
                return Encoding.ASCII.GetString(bytes);
            }
#endif
            // .NET Framework / older runtimes: the same string from the OS
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return WindowsProcessorName();
            if (File.Exists("/proc/cpuinfo"))
                foreach (string line in File.ReadAllLines("/proc/cpuinfo"))
                {
                    int colon = line.IndexOf(':');
                    if (colon > 0 && line.Substring(0, colon).Trim() == "model name") return line.Substring(colon + 1);
                }
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return MacBrand();
            return "";
        }

        // the distinct implementer:part pairs of the cores, in the order of first appearance (as C++)
        private static string LinuxArmParts()
        {
            if (!File.Exists("/proc/cpuinfo")) return "";
            var parts = new List<string>();
            int implementer = 0;
            foreach (string line in File.ReadAllLines("/proc/cpuinfo"))
            {
                int colon = line.IndexOf(':');
                if (colon < 0) continue;
                string key = line.Substring(0, colon).Trim(), value = line.Substring(colon + 1).Trim();
                if (!value.StartsWith("0x", StringComparison.Ordinal)) continue;
                if (!int.TryParse(value.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)) continue;
                if (key == "CPU implementer") implementer = v;
                else if (key == "CPU part")
                {
                    string p = implementer.ToString("x2", CultureInfo.InvariantCulture) + ":" + v.ToString("x3", CultureInfo.InvariantCulture);
                    if (!parts.Contains(p)) parts.Add(p);
                }
            }
            return parts.Count == 0 ? "" : "ARM " + string.Join(",", parts);
        }

        [DllImport("libc", EntryPoint = "sysctlbyname")]
        private static extern int SysctlByName(string name, byte[] value, ref IntPtr size, IntPtr newValue, IntPtr newSize);

        private static string MacBrand()
        {
            var buffer = new byte[256];
            var size = (IntPtr)(buffer.Length - 1);
            if (SysctlByName("machdep.cpu.brand_string", buffer, ref size, IntPtr.Zero, IntPtr.Zero) != 0) return "";
            return Encoding.UTF8.GetString(buffer, 0, Math.Max(0, (int)size - 1));
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegGetValueW")]
        private static extern int RegGetValue(IntPtr hkey, string subKey, string value, int flags, IntPtr type, StringBuilder? data, ref int dataBytes);

        private static string WindowsProcessorName()
        {
            var hklm = unchecked((IntPtr)(int)0x80000002);
            const string key = @"HARDWARE\DESCRIPTION\System\CentralProcessor\0";
            const int RrfRtRegSz = 0x2;
            int bytes = 0;
            if (RegGetValue(hklm, key, "ProcessorNameString", RrfRtRegSz, IntPtr.Zero, null, ref bytes) != 0 || bytes <= 0) return "";
            var sb = new StringBuilder(bytes / 2 + 1);
            if (RegGetValue(hklm, key, "ProcessorNameString", RrfRtRegSz, IntPtr.Zero, sb, ref bytes) != 0) return "";
            return sb.ToString();
        }
    }
}
