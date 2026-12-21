using System;
using System.Numerics;
using FullNumerics;

namespace FullNumerics.Tests
{
    /// <summary>
    /// The in-place division (Divide / Remainder / DivRem into existing numbers) and the one-word
    /// operations (Multiply by a ulong, DivRem by a ulong) against BigInteger: signs, every
    /// aliasing of results and operands, lengths up to the recursive division.
    /// </summary>
    [TestClass]
    public class FullIntWordOpsTests
    {
        private static BigInteger RandomBig(Random rnd, int maxWords)
        {
            var bytes = new byte[rnd.Next(1, maxWords * 8 + 1) + 1];
            rnd.NextBytes(bytes);
            bytes[bytes.Length - 1] = 0;
            var v = new BigInteger(bytes);
            return rnd.Next(2) == 0 ? v : -v;
        }

        private static ulong RandomWord(Random rnd)
        {
            ulong w = ((ulong)(uint)rnd.Next() << 32) | (uint)rnd.Next();
            return (rnd.Next(4)) switch { 0 => w >> rnd.Next(64), 1 => (ulong)rnd.Next(1, 20), _ => w };
        }

        [TestMethod]
        public void DivRemInto_AsBigInteger_EveryAliasing()
        {
            var rnd = new Random(53);
            foreach (int words in new[] { 1, 2, 3, 8, 40, 300 })
            {
                for (int i = 0; i < 40; i++)
                {
                    var a = RandomBig(rnd, words * 2);
                    var b = RandomBig(rnd, Math.Max(1, words / (1 + i % 3)));
                    if (b.IsZero) b = 7;
                    var eq = BigInteger.DivRem(a, b, out var er);

                    // fresh results
                    FullInt q = new FullInt(), r = new FullInt(), fa = (FullInt)a, fb = (FullInt)b;
                    FullInt.DivRem(q, r, fa, fb);
                    Assert.AreEqual(eq, (BigInteger)q, "q");
                    Assert.AreEqual(er, (BigInteger)r, "r");
                    Assert.AreEqual(a, (BigInteger)fa);
                    Assert.AreEqual(b, (BigInteger)fb);

                    // the quotient into the dividend, the remainder into the divisor
                    fa = (FullInt)a; fb = (FullInt)b;
                    FullInt.DivRem(fa, fb, fa, fb);
                    Assert.AreEqual(eq, (BigInteger)fa, "q into a");
                    Assert.AreEqual(er, (BigInteger)fb, "r into b");

                    // the other way round
                    fa = (FullInt)a; fb = (FullInt)b;
                    FullInt.DivRem(fb, fa, fa, fb);
                    Assert.AreEqual(eq, (BigInteger)fb, "q into b");
                    Assert.AreEqual(er, (BigInteger)fa, "r into a");

                    // Divide / Remainder into an operand
                    fa = (FullInt)a; fb = (FullInt)b;
                    FullInt.Divide(fa, fa, fb);
                    Assert.AreEqual(eq, (BigInteger)fa, "a /= b");
                    fa = (FullInt)a;
                    FullInt.Remainder(fb, fa, fb);
                    Assert.AreEqual(er, (BigInteger)fb, "b = a % b");
                    Assert.AreEqual(a, (BigInteger)fa, "a not changed");

                    // results reused (a long buffer from before)
                    FullInt.Multiply(q, (FullInt)a, (FullInt)a);
                    FullInt.Divide(q, (FullInt)a, (FullInt)b);
                    Assert.AreEqual(eq, (BigInteger)q, "q into a longer buffer");
                }
            }
            Assert.ThrowsException<DivideByZeroException>(() => FullInt.DivRem(new FullInt(), new FullInt(), 5, 0));
            var same = new FullInt();
            Assert.ThrowsException<ArgumentException>(() => FullInt.DivRem(same, same, 5, 3));
        }

        [TestMethod]
        public void RemainderAlone_EveryWay()
        {
            // every length the folding takes, around its divisor bound (2^61), the stack scratch and
            // the plain loop beyond it
            var rnd = new Random(67);
            foreach (int n in new[] { 3, 4, 15, 16, 17, 18, 19, 20, 33, 80, 255, 256, 257, 400 })
                foreach (ulong w in new[] { 3UL, 0xFFFFFFF1UL, (1UL << 61) - 1, 1UL << 61, (1UL << 61) + 1, ulong.MaxValue, 1UL << 63 })
                {
                    var bytes = new byte[n * 8 + 1];
                    rnd.NextBytes(bytes);
                    bytes[bytes.Length - 1] = 0;
                    bytes[bytes.Length - 2] |= 0x80;   // n full words
                    var a = new BigInteger(bytes);
                    if (rnd.Next(2) == 0) a = -a;
                    BigInteger.DivRem(a, w, out var er);
                    Assert.AreEqual(BigInteger.Abs(er), (BigInteger)FullInt.DivRem(null, (FullInt)a, w), $"{n} words mod {w}");
                }
        }

        [TestMethod]
        public void Words_AsBigInteger()
        {
            var rnd = new Random(59);
            foreach (int words in new[] { 1, 2, 3, 4, 9, 64, 500 })
            {
                for (int i = 0; i < 60; i++)
                {
                    var a = i == 0 ? BigInteger.Zero : RandomBig(rnd, words);
                    ulong w = RandomWord(rnd);

                    var fa = (FullInt)a;
                    var p = new FullInt();
                    FullInt.Multiply(p, fa, w);
                    Assert.AreEqual(a * w, (BigInteger)p, $"{a} * {w}");
                    FullInt.Multiply(fa, fa, w);
                    Assert.AreEqual(a * w, (BigInteger)fa, "a *= w");

                    if (w == 0) continue;
                    var eq = BigInteger.DivRem(a, w, out var er);
                    fa = (FullInt)a;
                    var q = new FullInt();
                    ulong r = FullInt.DivRem(q, fa, w);
                    Assert.AreEqual(eq, (BigInteger)q, $"{a} / {w}");
                    Assert.AreEqual(BigInteger.Abs(er), (BigInteger)r, "|r|");
                    Assert.AreEqual(a, (BigInteger)fa);
                    Assert.AreEqual(r, FullInt.DivRem(null, fa, w), "the remainder alone");
                    FullInt.DivRem(fa, fa, w);
                    Assert.AreEqual(eq, (BigInteger)fa, "a /= w");
                }
            }
            Assert.ThrowsException<DivideByZeroException>(() => FullInt.DivRem(null, 5, 0UL));
            Assert.IsFalse(((FullInt)0 * 1).IsNegative);
            var z = new FullInt();
            FullInt.Multiply(z, -5, 0UL);
            Assert.IsTrue(z.IsZero && !z.IsNegative, "-5 · 0 is 0, not negative");
            FullInt.DivRem(z, -3, 7UL);
            Assert.IsTrue(z.IsZero && !z.IsNegative, "-3 / 7 is 0, not negative");
        }

#if NET5_0_OR_GREATER
        [TestMethod]
        public void InPlace_DoesNotAllocate()
        {
            var rnd = new Random(61);
            var a = (FullInt)RandomBig(rnd, 40);
            var b = (FullInt)RandomBig(rnd, 13);
            FullInt q = new FullInt(), r = new FullInt(), p = new FullInt();
            for (int warm = 0; warm < 3; warm++)   // the results' buffers grow to their size once
            {
                FullInt.DivRem(q, r, a, b);
                FullInt.Multiply(p, a, 1234567UL);
                FullInt.DivRem(q, a, 1234567UL);
            }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                FullInt.DivRem(q, r, a, b);
                FullInt.Divide(q, a, b);
                FullInt.Remainder(r, a, b);
                FullInt.Multiply(p, a, 1234567UL);
                FullInt.DivRem(q, a, 1234567UL);
                FullInt.DivRem(null, a, 1234567UL);
            }
            Assert.AreEqual(0L, GC.GetAllocatedBytesForCurrentThread() - before, "bytes allocated by the in-place calls");
        }
#endif
    }
}
