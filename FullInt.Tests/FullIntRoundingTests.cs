using System;
using System.Numerics;
using FullNumerics;

namespace FullNumerics.Tests
{
    /// <summary>
    /// Rounded division and the powers of 10 against a reference built differently from the
    /// implementation: from the floor quotient and the two neighbours' distances.
    /// </summary>
    [TestClass]
    public class FullIntRoundingTests
    {
        private static readonly RoundingMode[] Modes =
        {
            RoundingMode.HalfEven, RoundingMode.HalfUp, RoundingMode.HalfDown,
            RoundingMode.Down, RoundingMode.Up, RoundingMode.Floor, RoundingMode.Ceiling,
        };

        private static BigInteger FloorDiv(BigInteger a, BigInteger b)
        {
            var q = BigInteger.DivRem(a, b, out var r);
            return !r.IsZero && (r.Sign < 0) != (b.Sign < 0) ? q - 1 : q;
        }

        private static BigInteger Reference(BigInteger a, BigInteger b, RoundingMode mode)
        {
            BigInteger lo = FloorDiv(a, b), hi = lo + 1;
            if (lo * b == a) return lo;
            // which neighbour is nearer: the sign of a/b - (lo + 1/2), times 2b
            int c = (2 * a - (2 * lo + 1) * b).Sign * b.Sign;
            BigInteger towardZero = lo.Sign >= 0 ? lo : hi, awayFromZero = lo.Sign >= 0 ? hi : lo;
            switch (mode)
            {
                case RoundingMode.Floor: return lo;
                case RoundingMode.Ceiling: return hi;
                case RoundingMode.Down: return towardZero;
                case RoundingMode.Up: return awayFromZero;
                default:
                    if (c != 0) return c > 0 ? hi : lo;
                    return mode == RoundingMode.HalfUp ? awayFromZero
                         : mode == RoundingMode.HalfDown ? towardZero
                         : lo.IsEven ? lo : hi;
            }
        }

        private static BigInteger RandomBig(Random rnd, int maxWords)
        {
            var bytes = new byte[rnd.Next(1, maxWords * 8 + 1) + 1];
            rnd.NextBytes(bytes);
            bytes[bytes.Length - 1] = 0;
            var v = new BigInteger(bytes);
            return rnd.Next(2) == 0 ? v : -v;
        }

        private static void CheckDivide(BigInteger a, BigInteger b)
        {
            foreach (var mode in Modes)
            {
                var want = Reference(a, b, mode);
                Assert.AreEqual(want, (BigInteger)FullInt.Divide((FullInt)a, (FullInt)b, mode), $"{a} / {b} {mode}");
                FullInt x = (FullInt)a, y = (FullInt)b;
                FullInt.Divide(x, x, y, mode);
                Assert.AreEqual(want, (BigInteger)x, $"into the dividend {mode}");
                x = (FullInt)a;
                FullInt.Divide(y, x, y, mode);
                Assert.AreEqual(want, (BigInteger)y, $"into the divisor {mode}");
                Assert.AreEqual(a, (BigInteger)x, "the dividend kept");
            }
        }

        [TestMethod]
        public void Divide_Rounded_AsReference()
        {
            var rnd = new Random(1221);
            for (int i = 0; i < 1500; i++)
            {
                var a = RandomBig(rnd, i % 50 == 0 ? 200 : 6);
                var b = RandomBig(rnd, 1 + rnd.Next(i % 3 == 0 ? 1 : 5));
                if (b.IsZero) b = 3;
                CheckDivide(a, b);
                CheckDivide(a * b, b);                       // exact
                var b2 = b * 2;
                CheckDivide(b2 * a + b, b2);                 // a tie
                CheckDivide(b2 * a - b, b2);                 // a tie
            }
            foreach (int a in new[] { -7, -6, -5, -3, -2, -1, 0, 1, 2, 3, 5, 6, 7 })
                foreach (int b in new[] { -4, -2, -1, 1, 2, 4 })
                    CheckDivide(a, b);
            Assert.ThrowsException<DivideByZeroException>(() => FullInt.Divide((FullInt)5, (FullInt)0, RoundingMode.HalfEven));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.Divide((FullInt)5, (FullInt)2, (RoundingMode)7));
        }

        [TestMethod]
        public void DivideByPow2_AsReference()
        {
            var rnd = new Random(1230);
            int[] ks = { 0, 1, 2, 3, 31, 63, 64, 65, 127, 128, 129, 200, 1000, 5000 };
            foreach (int k in ks)
            {
                var p = BigInteger.One << k;
                for (int i = 0; i < 40; i++)
                {
                    var v = RandomBig(rnd, i % 10 == 0 ? 120 : 4);
                    if (i == 1) v = 0;
                    if (i == 2) v = p * 7 + p / 2;        // a tie (k > 0)
                    if (i == 3) v = -(p * 8 + p / 2);
                    if (i == 4) v = p - 1;
                    if (i == 5) v = -p * 3;               // exact
                    if (i == 6) v = p / 2;                // 0.5
                    if (i == 7) v = -(p / 2) - 1;
                    foreach (var mode in Modes)
                    {
                        var want = Reference(v, p, mode);
                        Assert.AreEqual(want, (BigInteger)FullInt.DivideByPow2((FullInt)v, k, mode), $"{v} / 2^{k} {mode}");
                        var x = (FullInt)v;
                        FullInt.DivideByPow2(x, x, k, mode);
                        Assert.AreEqual(want, (BigInteger)x, "in place");
                    }
                }
            }
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.DivideByPow2((FullInt)5, -1, RoundingMode.HalfEven));
        }

        [TestMethod]
        public void MultiplyByPow10_Edges()
        {
            // the 5^k caches' edges, a value shorter and longer than 5^k, its sign, zero, in place
            var rnd = new Random(1231);
            foreach (int k in new[] { 20, 21, 64, 1023, 1024, 1025, 5000 })
            {
                var p = BigInteger.Pow(10, k);
                foreach (int words in new[] { 1, 2, 3, 40, 200, 1000 })
                {
                    var v = RandomBig(rnd, words);
                    foreach (var x in new[] { v, -v, BigInteger.Zero })
                    {
                        Assert.AreEqual(x * p, (BigInteger)FullInt.MultiplyByPow10((FullInt)x, k), $"{words} words · 10^{k}");
                        var f = (FullInt)x;
                        FullInt.MultiplyByPow10(f, f, k);
                        Assert.AreEqual(x * p, (BigInteger)f, "in place");
                        var r = (FullInt)12345;   // a result object holding something else
                        FullInt.MultiplyByPow10(r, (FullInt)x, k);
                        Assert.AreEqual(x * p, (BigInteger)r, "into another");
                    }
                }
            }
        }

        [TestMethod]
        public void Pow10_AsReference()
        {
            var rnd = new Random(1222);
            var ks = new int[80];
            for (int i = 0; i < 70; i++) ks[i] = i;
            int[] far = { 100, 500, 1023, 1024, 1100, 2000, 19 * 3, 38, 39, 40 };
            far.CopyTo(ks, 70);
            foreach (int k in ks)
            {
                var p = BigInteger.Pow(10, k);
                for (int i = 0; i < (k < 70 ? 30 : 6); i++)
                {
                    var v = RandomBig(rnd, i % 10 == 0 ? 60 : 4);
                    if (i == 1) v = 0;
                    if (i == 2) v = p * 7 + p / 2;    // a tie (k > 0)
                    if (i == 3) v = -(p * 8 + p / 2);
                    if (i == 4) v = p - 1;

                    Assert.AreEqual(v * p, (BigInteger)FullInt.MultiplyByPow10((FullInt)v, k), $"{v}·10^{k}");
                    var x = (FullInt)v;
                    FullInt.MultiplyByPow10(x, x, k);
                    Assert.AreEqual(v * p, (BigInteger)x, "in place");

                    foreach (var mode in Modes)
                    {
                        var want = Reference(v, p, mode);
                        Assert.AreEqual(want, (BigInteger)FullInt.DivideByPow10((FullInt)v, k, mode), $"{v} / 10^{k} {mode}");
                        x = (FullInt)v;
                        FullInt.DivideByPow10(x, x, k, mode);
                        Assert.AreEqual(want, (BigInteger)x, "in place");
                    }

                    var q = BigInteger.DivRem(v, p, out var r);
                    var (fq, fr) = FullInt.DivRemByPow10((FullInt)v, k);
                    Assert.AreEqual(q, (BigInteger)fq, $"{v} div 10^{k}");
                    Assert.AreEqual(r, (BigInteger)fr, $"{v} rem 10^{k}");
                    FullInt a = (FullInt)v, b = new FullInt(9);
                    FullInt.DivRemByPow10(a, b, a, k);
                    Assert.AreEqual(q, (BigInteger)a, "q into value");
                    Assert.AreEqual(r, (BigInteger)b, "r beside");
                    a = (FullInt)v; b = new FullInt(9);
                    FullInt.DivRemByPow10(b, a, a, k);
                    Assert.AreEqual(q, (BigInteger)b, "q beside");
                    Assert.AreEqual(r, (BigInteger)a, "r into value");
                }
            }
            // around the bit-length shortcut (quotient 0 below half of 10^k), and a huge exponent
            foreach (int k in new[] { 20, 21, 39, 40, 41, 100, 1023, 1024, 1100, 2000 })
            {
                var p = BigInteger.Pow(10, k);
                var vs = new System.Collections.Generic.List<BigInteger> { p / 2 - 1, p / 2, p / 2 + 1, p - 1, p };
                int c = (int)Math.Floor(k * 3.321928094887362);
                for (int b = c - 3; b <= c + 2; b++) vs.Add((BigInteger.One << b) - 1);
                int n = vs.Count;
                for (int j = 0; j < n; j++) vs.Add(-vs[j]);
                foreach (var v in vs)
                {
                    foreach (var mode in Modes)
                        Assert.AreEqual(Reference(v, p, mode), (BigInteger)FullInt.DivideByPow10((FullInt)v, k, mode), $"{v} / 10^{k} {mode}");
                    var q = BigInteger.DivRem(v, p, out var r);
                    var (fq, fr) = FullInt.DivRemByPow10((FullInt)v, k);
                    Assert.AreEqual(q, (BigInteger)fq, $"{v} div 10^{k}");
                    Assert.AreEqual(r, (BigInteger)fr, $"{v} rem 10^{k}");
                }
            }
            foreach (var mode in Modes)
            {
                int up = mode == RoundingMode.Up || mode == RoundingMode.Ceiling ? 1 : 0;
                int down = mode == RoundingMode.Up || mode == RoundingMode.Floor ? -1 : 0;
                Assert.AreEqual(up, (int)FullInt.DivideByPow10(new FullInt(5), int.MaxValue, mode), $"5 / 10^max {mode}");
                Assert.AreEqual(down, (int)FullInt.DivideByPow10(new FullInt(-5), int.MaxValue, mode), $"-5 / 10^max {mode}");
            }
            var (hq, hr) = FullInt.DivRemByPow10(new FullInt(-12345), int.MaxValue);
            Assert.IsTrue(hq.IsZero && hr == -12345, "DivRemByPow10 huge exponent");

            var one = new FullInt(1);
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.MultiplyByPow10(one, -1));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.DivideByPow10(one, -1, RoundingMode.Down));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.DivideByPow10(one, 2, (RoundingMode)(-1)));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.DivRemByPow10(one, -1));
            Assert.ThrowsException<ArgumentException>(() => FullInt.DivRemByPow10(one, one, new FullInt(5), 1));
            Assert.AreEqual(0, (int)default(RoundingMode));
            Assert.AreEqual(RoundingMode.HalfEven, default(RoundingMode));
        }

#if NET5_0_OR_GREATER
        [TestMethod]
        public void InPlace_DoesNotAllocate()
        {
            var rnd = new Random(63);
            var a = (FullInt)RandomBig(rnd, 40);
            var b = (FullInt)RandomBig(rnd, 13);
            FullInt q = new FullInt(), r = new FullInt(), p = new FullInt();
            for (int warm = 0; warm < 3; warm++)   // buffers, the scratch remainder and the cached powers once
            {
                foreach (var mode in Modes) { FullInt.Divide(q, a, b, mode); FullInt.DivideByPow10(q, a, 30, mode); FullInt.DivideByPow10(q, a, 7, mode); }
                FullInt.MultiplyByPow10(p, a, 7);
                FullInt.MultiplyByPow10(p, a, 30);
                FullInt.DivRemByPow10(q, r, a, 7);
                FullInt.DivRemByPow10(q, r, a, 30);
            }
            // a loop of one operation allocates nothing; its first call may replace a result's array
            // once, when the operation before left one far longer (FullInt.WritableBuffer)
            void None(string what, Action op)
            {
                op();
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 20; i++) op();
                Assert.AreEqual(0L, GC.GetAllocatedBytesForCurrentThread() - before, $"bytes allocated by {what}");
            }
            foreach (var mode in Modes)
            {
                None($"Divide {mode}", () => FullInt.Divide(q, a, b, mode));
                None($"DivideByPow10 30 {mode}", () => FullInt.DivideByPow10(q, a, 30, mode));
                None($"DivideByPow10 7 {mode}", () => FullInt.DivideByPow10(q, a, 7, mode));
            }
            None("MultiplyByPow10 7", () => FullInt.MultiplyByPow10(p, a, 7));
            None("MultiplyByPow10 30", () => FullInt.MultiplyByPow10(p, a, 30));
            None("DivRemByPow10 7", () => FullInt.DivRemByPow10(q, r, a, 7));
            None("DivRemByPow10 30", () => FullInt.DivRemByPow10(q, r, a, 30));
        }
#endif
    }
}
