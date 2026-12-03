using System;
using System.Threading;

namespace FullNumerics.Tests
{
    /// <summary>
    /// The thresholds (Karatsuba, NewtonDivision, DecimalConversion ...) are global, and the tests run
    /// in parallel - the data rows of one test method too (one per core). A test that changes one
    /// and restores it holds this lock meanwhile: otherwise two of them interleave, the second
    /// saves the first's temporary value and restores it after the first has restored the real one
    /// (it stayed for the rest of the run: CyclicFrom at int.MaxValue).
    ///   using var settings = TestSettingsLock.Take();
    /// </summary>
    internal static class TestSettingsLock
    {
        private static readonly object Gate = new();

        public static Holder Take()
        {
            Monitor.Enter(Gate);
            return new Holder();
        }

        public readonly struct Holder : IDisposable
        {
            public void Dispose() => Monitor.Exit(Gate);
        }
    }
}
