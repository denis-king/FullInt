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

        private static BigInteger RandomBig(Random rnd, int words)
        {
            var bytes = new byte[words * 8 + 1];
            rnd.NextBytes(bytes);
            bytes[bytes.Length - 1] = 0;
            return new BigInteger(bytes);
        }
    }
}
