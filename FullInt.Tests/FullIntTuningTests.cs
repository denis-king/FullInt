using System;
using System.IO;
using System.Linq;
using System.Numerics;
using FullNumerics;

namespace FullNumerics.Tests
{
    /// <summary>
    /// FullIntTuning: the settings by name, the profile text, TrySave keeping the other sections,
    /// the refusals (C++: TuningCheck in fullint_tests.cpp).
    /// </summary>
    [TestClass]
    // apart from the other tests: SettingsByName sets every threshold to its minimum, and an
    // operation of a test running meanwhile read ToString's thresholds mid-change (CI: zero printed
    // as ""); changing them while other threads compute is not supported (FullIntTuning remarks)
    [DoNotParallelize]
    public class FullIntTuningTests
    {
        public TestContext TestContext { get; set; } = null!;

        // raw: another test may have left a value outside the profile's range ("never": int.MaxValue)
        private static int[] Snapshot() => FullIntTuning.Settings.Select(s => s.RawValue).ToArray();

        private static void Restore(int[] values)
        {
            var settings = FullIntTuning.Settings;
            for (int i = 0; i < values.Length; i++) settings[i].RawValue = values[i];
        }

        [TestMethod]
        public void StrongCore()
        {
            int core = FullIntTuning.StrongCore();
            TestContext.WriteLine($"strong core: {core}");
            if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.OSX)) { Assert.AreEqual(-1, core); return; }
            long mask = (long)System.Diagnostics.Process.GetCurrentProcess().ProcessorAffinity;
            Assert.IsTrue(core >= 0 && core < 64 && ((mask >> core) & 1) != 0, $"core {core}, mask {mask:x}");
        }

        [TestMethod]
        public void AutoProfileSetting()
        {
            // FULLINT_PROFILE / FullInt.Profile: auto, auto:<path>, or a path to load
            Assert.IsTrue(FullIntTuning.IsAuto("auto", out string? path)); Assert.IsNull(path);
            Assert.IsTrue(FullIntTuning.IsAuto("auto:", out path)); Assert.IsNull(path);
            Assert.IsTrue(FullIntTuning.IsAuto(@"auto:C:\p\fullint.profile", out path)); Assert.AreEqual(@"C:\p\fullint.profile", path);
            Assert.IsTrue(FullIntTuning.IsAuto("auto:/var/x.profile", out path)); Assert.AreEqual("/var/x.profile", path);
            Assert.IsFalse(FullIntTuning.IsAuto(null, out _));
            Assert.IsFalse(FullIntTuning.IsAuto("fullint.profile", out _));
            Assert.IsFalse(FullIntTuning.IsAuto("Auto", out _));
            Assert.IsFalse(FullIntTuning.IsAuto("autotune.profile", out _));

            string? def = FullIntTuning.DefaultProfilePath();
            TestContext.WriteLine($"default profile path: {def ?? "(none)"}");
            Assert.IsNotNull(def);   // the test machines have LOCALAPPDATA / HOME
            Assert.AreEqual("fullint.profile", System.IO.Path.GetFileName(def));
            Assert.IsTrue(System.IO.Path.IsPathRooted(def), def);
        }

        [TestMethod]
        public void SettingsByName()
        {
            Assert.IsNull(FullIntTuning.EnvironmentError, FullIntTuning.EnvironmentError);
            Assert.IsFalse(string.IsNullOrEmpty(FullIntTuning.CpuId));
            TestContext.WriteLine($"CPU: {FullIntTuning.CpuId}, family '{FullIntTuning.CpuFamily}', section {FullIntTuning.Section}");

            using var settingsLock = TestSettingsLock.Take();   // the thresholds are global
            var saved = Snapshot();
            try
            {
                foreach (var s in FullIntTuning.Settings)
                {
                    Assert.AreSame(s, FullIntTuning.Find(s.Name));
                    Assert.IsTrue(s.Value >= s.Min && s.Value <= s.Max, $"default in range: {s.Name} = {s.Value}");
                    int v = s.Value;
                    Assert.ThrowsException<ArgumentOutOfRangeException>(() => s.Value = s.Min - 1, s.Name);
                    Assert.AreEqual(v, s.Value, s.Name);
                    s.Value = s.Min;
                    Assert.AreEqual(s.Min, s.Value, s.Name);
                }
                Assert.IsNull(FullIntTuning.Find("nosuch"));
            }
            finally { Restore(saved); }
        }

        [TestMethod]
        public void ProfileLoadSave()
        {
            using var settingsLock = TestSettingsLock.Take();   // the thresholds are global
            var saved = Snapshot();
            var kara = FullIntTuning.Find("kara")!;
            var toom3 = FullIntTuning.Find("toom3")!;
            string sec = FullIntTuning.Section;
            string path = Path.Combine(Path.GetTempPath(), "fullint_tuning_test_" + Guid.NewGuid().ToString("N") + ".profile");
            try
            {
                // the own section applies; the others and unknown names are skipped
                string text = "# test\ncpu = " + FullIntTuning.CpuId + "\n\n[cpp-x64]\nkara = 999\n\n[" + sec
                    + "]\r\nkara = 33   # comment\r\ntoom3=301\nfuture = 5\n";
                Assert.IsTrue(FullIntTuning.TryLoadText(text, out string? error), error);
                Assert.AreEqual(33, kara.Value);
                Assert.AreEqual(301, toom3.Value);

                // the products stay right with the loaded thresholds
                var rnd = new Random(7);
                foreach (int words in new[] { 40, 400, 1000 })
                {
                    var a = RandomBig(rnd, words);
                    var b = RandomBig(rnd, words);
                    Assert.AreEqual(a * b, (BigInteger)((FullInt)a * (FullInt)b), $"product at {words} words");
                }

                // refused as a whole
                Assert.IsFalse(FullIntTuning.TryLoadText("[" + sec + "]\nkara = 40\ntoom3 = 1\n", out _));
                Assert.AreEqual(33, kara.Value, "out of range refuses all");
                Assert.IsFalse(FullIntTuning.TryLoadText("[" + sec + "]\nkara = 4x\n", out _), "not a number");
                if (FullIntTuning.CpuId != "unknown")
                {
                    Assert.IsFalse(FullIntTuning.TryLoadText("cpu = Some Other CPU\n[" + sec + "]\nkara = 40\n", out error));
                    StringAssert.Contains(error, "Some Other CPU");
                    Assert.AreEqual(33, kara.Value, "another CPU");
                }
                Assert.IsFalse(FullIntTuning.TryLoadText("[" + sec + "]\nkara\n", out _), "a line without =");

                // TrySave: the own section rewritten, the others kept; then TryLoad gives the same values
                File.WriteAllText(path, "# mine\ncpu = " + FullIntTuning.CpuId + "\n\n[cpp-x64]\nkara = 24   # keep\n\n[" + sec + "]\nkara = 7\n");
                Assert.IsTrue(FullIntTuning.TrySave(path, out error), error);
                string written = File.ReadAllText(path);
                StringAssert.Contains(written, "# mine");
                StringAssert.Contains(written, "kara = 24   # keep");
                StringAssert.Contains(written, "kara = 33");
                Assert.IsFalse(written.Contains("kara = 7"), written);
                Restore(saved);
                Assert.IsTrue(FullIntTuning.TryLoad(path, out error), error);
                Assert.AreEqual(33, kara.Value);
                Assert.AreEqual(301, toom3.Value);

                File.Delete(path);
                Assert.IsFalse(FullIntTuning.TryLoad(path, out _), "no file");
            }
            finally
            {
                Restore(saved);
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [TestMethod]
        public void TuneOneSetting()
        {
            using var settingsLock = TestSettingsLock.Take();   // the thresholds are global
            var saved = Snapshot();
            try
            {
                int lines = 0;
                var options = new FullIntTuneOptions { Quick = true, Only = new[] { "kara" }, Log = _ => lines++ };
                Assert.IsTrue(FullIntTuning.TryTune(options, out string? error), error);
                Assert.IsTrue(lines > 2, "logs");
                var kara = FullIntTuning.Find("kara")!;
                Assert.IsTrue(kara.Value >= kara.Min && kara.Value <= kara.Max);
            }
            finally { Restore(saved); }
        }

        // TryEnsureProfile: tunes and saves when there is no profile of this CPU with this section,
        // loads one that is there, replaces another CPU's, keeps another library's section, refuses a broken one
        [TestMethod]
        public void EnsureProfile()
        {
            using var settingsLock = TestSettingsLock.Take();
            var saved = Snapshot();
            string path = Path.Combine(Path.GetTempPath(), $"fullint-ensure-{Guid.NewGuid():N}.profile");
            string own = "[" + FullIntTuning.Section + "]";
            var quick = new FullIntTuneOptions { Quick = true, LargeCheck = false, Only = new[] { "kara" } };
            var kara = FullIntTuning.Find("kara")!;
            try
            {
                Assert.IsTrue(FullIntTuning.TryEnsureProfile(path, quick, out bool tuned, out string? error), error);
                Assert.IsTrue(tuned, "no file: tuned");
                StringAssert.Contains(File.ReadAllText(path), own);
                kara.Value = 7;
                Assert.IsTrue(FullIntTuning.TryEnsureProfile(path, quick, out tuned, out error), error);
                Assert.IsFalse(tuned, "a profile: loaded");
                Assert.AreNotEqual(7, kara.Value);
                if (FullIntTuning.CpuId != "unknown")
                {
                    File.WriteAllText(path, "cpu = Some Other CPU\n" + own + "\nkara = 40\n");
                    Assert.IsTrue(FullIntTuning.TryEnsureProfile(path, quick, out tuned, out error), error);
                    Assert.IsTrue(tuned, "another CPU: tuned");
                    string text = File.ReadAllText(path);
                    Assert.IsFalse(text.Contains("Some Other CPU"), text);
                    StringAssert.Contains(text, own);
                }
                // the section's version: another one's (or none: written before versions were) tuned again
                StringAssert.Contains(File.ReadAllText(path), "version = " + FullIntTuning.LibraryVersion);
                foreach (string stale in new[] { "", "version = 0.0.1\n" })
                {
                    File.WriteAllText(path, "cpu = " + FullIntTuning.CpuId + "\n" + own + "\n" + stale + "kara = 40\n");
                    Assert.IsTrue(FullIntTuning.TryEnsureProfile(path, quick, out tuned, out error), error);
                    Assert.IsTrue(tuned, "another version's section: tuned (" + stale.Trim() + ")");
                    StringAssert.Contains(File.ReadAllText(path), "version = " + FullIntTuning.LibraryVersion);
                }
                Assert.IsTrue(FullIntTuning.TryEnsureProfile(path, quick, out tuned, out error), error);
                Assert.IsFalse(tuned, "this version's section: loaded");
                File.WriteAllText(path, "cpu = " + FullIntTuning.CpuId + "\n[cpp-other]\nkara = 24\n");
                Assert.IsTrue(FullIntTuning.TryEnsureProfile(path, quick, out tuned, out error), error);
                Assert.IsTrue(tuned, "no own section: tuned");
                StringAssert.Contains(File.ReadAllText(path), "[cpp-other]");
                StringAssert.Contains(File.ReadAllText(path), own);
                File.WriteAllText(path, "[broken\n");
                Assert.IsFalse(FullIntTuning.TryEnsureProfile(path, quick, out tuned, out _));
                Assert.IsFalse(tuned, "broken: not tuned");
                Assert.AreEqual("[broken\n", File.ReadAllText(path));
            }
            finally
            {
                Restore(saved);
                if (File.Exists(path)) File.Delete(path);
            }
        }

        // EnsureProfileInBackground: the tuner on its own thread and its own snapshot while this
        // thread computes (the results checked against BigInteger throughout); the tuned values
        // applied and saved at the end, a second call loads them at once
        [TestMethod]
        public void TuneInBackground()
        {
            using var settingsLock = TestSettingsLock.Take();
            var saved = Snapshot();
            string path = Path.Combine(Path.GetTempPath(), $"fullint-background-{Guid.NewGuid():N}.profile");
            var options = new FullIntTuneOptions { Quick = true, LargeCheck = false, Only = new[] { "kara", "toom3", "bz" } };
            var rng = new Random(20261214);
            try
            {
                var task = FullIntTuning.EnsureProfileInBackground(path, options);
                int checks = 0;
                while (!task.IsCompleted || checks < 20)
                {
                    int n = rng.Next(1, 400), m = rng.Next(1, 300);
                    var bytesA = new byte[8 * n + 1];
                    var bytesB = new byte[8 * m + 1];
                    rng.NextBytes(bytesA);
                    rng.NextBytes(bytesB);
                    bytesA[bytesA.Length - 1] = 0;
                    bytesB[bytesB.Length - 1] = 0;
                    var ba = new BigInteger(bytesA) + 1;
                    var bb = new BigInteger(bytesB) + 1;
                    var a = FullInt.Parse(ba.ToString());
                    var b = FullInt.Parse(bb.ToString());
                    Assert.AreEqual((ba * bb).ToString(), (a * b).ToString());
                    Assert.AreEqual((ba / bb).ToString(), (a / b).ToString());
                    Assert.AreEqual((ba % bb).ToString(), (a % b).ToString());
                    checks++;
                }
                Assert.IsTrue(task.Result, "tuned in the background");
                StringAssert.Contains(File.ReadAllText(path), "[" + FullIntTuning.Section + "]");
                var again = FullIntTuning.EnsureProfileInBackground(path, options);
                Assert.IsTrue(again.IsCompleted && !again.Result, "a profile: loaded at once");
            }
            finally
            {
                Restore(saved);
                if (File.Exists(path)) File.Delete(path);
            }
        }

        // every kernel version the CPU runs gives the same results; one it cannot run is refused
        // (by Value and in a profile), never switched to
        [TestMethod]
        public void KernelVersions()
        {
            using var settingsLock = TestSettingsLock.Take();   // the settings are global
            var saved = Snapshot();
            string sec = FullIntTuning.Section;
            try
            {
                var rnd = new Random(11);
                var cases = new[] { 1, 2, 3, 5, 8, 17, 40, 130 }.Select(w => (RandomBig(rnd, 2 * w + 3), RandomBig(rnd, w) | 1)).ToArray();
                foreach (string name in new[] { "kmul", "klogic", "kdiv", "ktodec" })
                {
                    var s = FullIntTuning.Find(name)!;
                    Assert.IsNotNull(s.ValueNames, name);
                    Assert.AreEqual("auto", s.Format(s.Value), name + ": auto by default");
                    for (int v = 0; v < s.ValueNames!.Count; v++)
                    {
                        string? why = s.Check(v);
                        if (why != null)
                        {
                            Assert.ThrowsException<ArgumentException>(() => s.Value = v, name + " = " + s.Format(v));
                            Assert.IsFalse(FullIntTuning.TryLoadText("[" + sec + "]\n" + name + " = " + s.Format(v) + "\n", out string? error));
                            StringAssert.Contains(error, "not available");
                            continue;
                        }
                        Assert.IsTrue(FullIntTuning.TryLoadText("[" + sec + "]\n" + name + " = " + s.Format(v) + "\n", out string? e2), e2);
                        Assert.AreEqual(v, s.Value);
                        TestContext.WriteLine($"{name} = {s.Format(v)}");
                        foreach (var (a, b) in cases)
                        {
                            FullInt fa = (FullInt)a, fb = (FullInt)b;
                            string at = $"{name} = {s.Format(v)}, {b.ToByteArray().Length} bytes";
                            Assert.AreEqual(a * b, (BigInteger)(fa * fb), "a * b, " + at);
                            Assert.AreEqual(b * b, (BigInteger)(fb * fb), "b * b, " + at);
                            Assert.AreEqual(a / b, (BigInteger)(fa / fb), "a / b, " + at);
                            Assert.AreEqual(a % b, (BigInteger)(fa % fb), "a % b, " + at);
                            Assert.AreEqual(a % 1000000007, (BigInteger)(fa % 1000000007), "a % word, " + at);
                            Assert.AreEqual(a & b, (BigInteger)(fa & fb), "a & b, " + at);
                            Assert.AreEqual(a ^ b, (BigInteger)(fa ^ fb), "a ^ b, " + at);
                            Assert.AreEqual(a << 77, (BigInteger)(fa << 77), "a << 77, " + at);
                            Assert.AreEqual(a.CompareTo(b), FullInt.Compare(fa, fb), "compare, " + at);
                            Assert.AreEqual(a.ToString(), fa.ToString(), "ToString, " + at);
                        }
                    }
                    s.Value = 0;
                }
                Assert.IsFalse(FullIntTuning.TryLoadText("[" + sec + "]\nkmul = fast\n", out string? e3), "not a version's name");
                StringAssert.Contains(e3, "fast");

                // the tuner on the kernel groups (the ones with a choice here)
                var options = new FullIntTuneOptions { Quick = true, LargeCheck = false, Only = new[] { "kmul", "kdiv" }, Log = l => TestContext.WriteLine(l) };
                Assert.IsTrue(FullIntTuning.TryTune(options, out string? error4), error4);
                Assert.IsNull(FullIntTuning.Find("kmul")!.Check(FullIntTuning.Find("kmul")!.Value));
            }
            finally { Restore(saved); }
        }

        private static BigInteger RandomBig(Random rnd, int words)
        {
            var bytes = new byte[words * 8 + 1];
            rnd.NextBytes(bytes);
            bytes[bytes.Length - 1] = 0;
            return new BigInteger(bytes);
        }
    }
}
