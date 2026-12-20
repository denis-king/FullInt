using System;
using System.Numerics;
using FullNumerics;

namespace FullNumerics.Tests
{
    /// <summary>
    /// Number theory against BigInteger (where it has the operation) or the definition: the
    /// greatest common divisor and the least common multiple so far.
    /// </summary>
    [TestClass]
    public class FullIntNumberTheoryTests
    {
        private static BigInteger RandomBig(Random rnd, int maxWords)
        {
            var bytes = new byte[rnd.Next(1, maxWords * 8 + 1) + 1];
            rnd.NextBytes(bytes);
            bytes[bytes.Length - 1] = 0;   // non-negative
            var v = new BigInteger(bytes);
            return rnd.Next(2) == 0 ? v : -v;
        }

        private static void CheckGcd(BigInteger a, BigInteger b)
        {
            var expected = BigInteger.GreatestCommonDivisor(a, b);
            FullInt fa = (FullInt)a, fb = (FullInt)b;
            var g = FullInt.GreatestCommonDivisor(fa, fb);
            Assert.AreEqual(expected, (BigInteger)g, $"gcd({a}, {b})");
            Assert.AreEqual(expected, (BigInteger)FullInt.GreatestCommonDivisor(fb, fa), "symmetric");
            Assert.IsFalse(ReferenceEquals(g, fa) || ReferenceEquals(g, fb));
            Assert.AreEqual(a, (BigInteger)fa, "the arguments are not changed");
            Assert.AreEqual(b, (BigInteger)fb);
        }

        [TestMethod]
        public void Gcd_Random_AsBigInteger()
        {
            var rnd = new Random(41);
            for (int i = 0; i < 3000; i++)
            {
                int words = i % 50 == 0 ? 300 : i % 5 == 0 ? 40 : 4;
                var a = RandomBig(rnd, words);
                var b = RandomBig(rnd, rnd.Next(2) == 0 ? words : Math.Max(1, words / 3));
                CheckGcd(a, b);
                // a common factor, so the result is long
                var c = RandomBig(rnd, Math.Max(1, words / 2));
                CheckGcd(a * c, b * c);
            }
        }

        [TestMethod]
        public void Gcd_BothCofactorWays()
        {
            // the 62-bit and the 128-bit Lehmer passes at every length (the threshold moved)
            int saved = Gcd.DoubleFrom;
            try
            {
                foreach (int from in new[] { 2, int.MaxValue })
                {
                    Gcd.DoubleFrom = from;
                    var rnd = new Random(43 + from % 7);
                    for (int i = 0; i < 1500; i++)
                    {
                        int words = i % 30 == 0 ? 200 : i % 3 == 0 ? 20 : 3;
                        var a = RandomBig(rnd, words);
                        var b = RandomBig(rnd, words);
                        CheckGcd(a, b);
                        var c = RandomBig(rnd, Math.Max(1, words / 2));
                        CheckGcd(a * c, b * c);
                    }
                    BigInteger f0 = 0, f1 = 1;
                    for (int i = 0; i < 3000; i++) { var t = f0 + f1; f0 = f1; f1 = t; }
                    CheckGcd(f1, f0);
                    CheckGcd(BigInteger.Pow(2, 127) - 1, BigInteger.Pow(2, 126) + 12345);   // two words: exact top bits
                }
            }
            finally
            {
                Gcd.DoubleFrom = saved;
            }
        }

        [TestMethod]
        public void Gcd_Edges()
        {
            CheckGcd(0, 0);
            CheckGcd(0, 5);
            CheckGcd(-7, 0);
            CheckGcd(1, -1);
            CheckGcd(ulong.MaxValue, ulong.MaxValue - 1);
            CheckGcd(BigInteger.Pow(2, 200), BigInteger.Pow(2, 130) * 3);
            CheckGcd(BigInteger.Pow(2, 64), BigInteger.Pow(2, 64));
            CheckGcd(BigInteger.Pow(10, 300) + 1, 7);
            CheckGcd(BigInteger.Pow(3, 500), BigInteger.Pow(3, 499) * 2);
            var big = BigInteger.Pow(7, 3000);
            CheckGcd(big, big);
            CheckGcd(big, -big);
            CheckGcd(big, big * 5 + 1);
            CheckGcd(big * BigInteger.Pow(2, 777), big * BigInteger.Pow(2, 100) * 3);
            // consecutive Fibonacci numbers: every quotient 1, the most steps
            BigInteger f0 = 0, f1 = 1;
            for (int i = 0; i < 12000; i++)
            {
                var t = f0 + f1; f0 = f1; f1 = t;
                if (i % 997 == 0) CheckGcd(f1, f0);
            }
            CheckGcd(f1, f0);
            CheckGcd(f1 * 6, f0 * 4);
        }

        [TestMethod]
        public void Lcm_AsDefinition()
        {
            var rnd = new Random(42);
            for (int i = 0; i < 1000; i++)
            {
                var a = RandomBig(rnd, i % 10 == 0 ? 50 : 3);
                var b = RandomBig(rnd, i % 10 == 0 ? 50 : 3);
                var expected = a.IsZero || b.IsZero ? BigInteger.Zero : BigInteger.Abs(a * b) / BigInteger.GreatestCommonDivisor(a, b);
                Assert.AreEqual(expected, (BigInteger)FullInt.LeastCommonMultiple((FullInt)a, (FullInt)b), $"lcm({a}, {b})");
            }
            Assert.IsTrue(FullInt.LeastCommonMultiple(0, 5).IsZero);
            Assert.AreEqual(12L, (long)FullInt.LeastCommonMultiple(-4, 6));
        }
    }
}
