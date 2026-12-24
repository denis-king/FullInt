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
        public void Gcd_HalfGcd()
        {
            // the half gcd from short lengths, its recursion deep (a small leaf): the gcd and the
            // extended gcd as BigInteger, on random, common-factor, Fibonacci and near-equal operands
            using var settings = TestSettingsLock.Take();   // the thresholds are global
            int savedFrom = Gcd.HalfFrom, savedLeaf = Gcd.LeafBits, savedExt = Gcd.ExtendedHalfFrom, savedJacobi = Gcd.JacobiHalfFrom;
            try
            {
                foreach (var (from, leaf) in new[] { (3, 64 * 3), (6, 64 * 12), (20, 64 * 40) })
                {
                    Gcd.HalfFrom = from;
                    Gcd.ExtendedHalfFrom = from;
                    Gcd.JacobiHalfFrom = from;
                    Gcd.LeafBits = leaf;
                    var rnd = new Random(47 + from);
                    for (int i = 0; i < 120; i++)
                    {
                        int words = 8 + rnd.Next(i % 10 == 0 ? 400 : 80);
                        var a = BigInteger.Abs(RandomBig(rnd, words));
                        var b = BigInteger.Abs(RandomBig(rnd, words));
                        if (i % 4 == 1) { var c = BigInteger.Abs(RandomBig(rnd, words / 2)) + 1; a *= c; b *= c; }
                        if (i % 4 == 2) b = a - BigInteger.Abs(RandomBig(rnd, 2));
                        if (i % 2 == 0) a = -a;
                        CheckGcd(a, b);
                        CheckExtendedGcd(a, b);
                        var n = BigInteger.Abs(b) | 1;
                        Assert.AreEqual(JacobiBinary(a, n), FullInt.JacobiSymbol((FullInt)a, (FullInt)n), "half gcd Jacobi");
                        Assert.AreEqual(JacobiBinary(n - 1, n), FullInt.JacobiSymbol((FullInt)(n - 1), (FullInt)n), "half gcd Jacobi n - 1");
                    }
                    BigInteger f0 = 0, f1 = 1;
                    for (int i = 0; i < 20000; i++) { var t = f0 + f1; f0 = f1; f1 = t; }
                    CheckGcd(f1, f0);
                    CheckExtendedGcd(f1, f0);
                    Assert.AreEqual(JacobiBinary(f0, f1 | 1), FullInt.JacobiSymbol((FullInt)f0, (FullInt)(f1 | 1)), "half gcd Jacobi Fibonacci");
                }
            }
            finally
            {
                Gcd.HalfFrom = savedFrom;
                Gcd.LeafBits = savedLeaf;
                Gcd.ExtendedHalfFrom = savedExt;
                Gcd.JacobiHalfFrom = savedJacobi;
            }
        }

        [TestMethod]
        public void Gcd_BothCofactorWays()
        {
            // the Lehmer passes with 31-bit and with 62-bit (two-half) cofactors at every length (the
            // threshold moved)
            using var settings = TestSettingsLock.Take();   // the thresholds are global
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
                    for (int i = 0; i < 300; i++)
                    {
                        // just over 128 bits (the two halves' window is nearly the whole numbers), and
                        // lengths a word or more apart
                        var top = BigInteger.Pow(2, 128 + rnd.Next(8));
                        CheckGcd(top + RandomBig(rnd, 2), top / 2 + RandomBig(rnd, 2));
                        CheckGcd(RandomBig(rnd, 3 + i % 5), RandomBig(rnd, 2 + i % 5));
                    }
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

        private static void CheckModPow(BigInteger v, BigInteger e, BigInteger m)
        {
            var expected = BigInteger.ModPow(v, e, m);
            FullInt fv = (FullInt)v, fe = (FullInt)e, fm = (FullInt)m;
            var r = FullInt.ModPow(fv, fe, fm);
            Assert.AreEqual(expected, (BigInteger)r, $"ModPow({v}, {e}, {m})");
            Assert.AreEqual(v, (BigInteger)fv, "the arguments are not changed");
            Assert.AreEqual(e, (BigInteger)fe);
            Assert.AreEqual(m, (BigInteger)fm);
        }

        private static BigInteger RandomPositive(Random rnd, int words)
        {
            var bytes = new byte[words * 8 + 1];
            rnd.NextBytes(bytes);
            bytes[bytes.Length - 1] = 0;
            return new BigInteger(bytes);
        }

        [TestMethod]
        public void ModPow_Random_AsBigInteger()
        {
            var rnd = new Random(43);
            using var settings = TestSettingsLock.Take();   // the thresholds are global
            int saved = ModPower.MontgomeryUpTo, savedRedc = ModPower.RedcFrom;
            try
            {
                foreach (int upTo in new[] { int.MaxValue, 0 })   // every way at every length
                foreach (int redc in new[] { 8, 1, int.MaxValue })
                {
                    ModPower.MontgomeryUpTo = upTo;
                    ModPower.RedcFrom = redc;
                    foreach (int words in new[] { 1, 2, 3, 5, 8, 17, 33, 40 })
                    {
                        for (int i = 0; i < 12; i++)
                        {
                            var m = RandomPositive(rnd, words);
                            if (m.IsZero) continue;
                            if (i % 3 == 0) m |= 1;              // odd
                            else if (i % 3 == 1) m &= ~BigInteger.One;   // even
                            if (m.IsZero) m = 2;
                            var v = RandomBig(rnd, words + 1);
                            var e = RandomPositive(rnd, rnd.Next(1, 4)) >> rnd.Next(0, 150);
                            CheckModPow(v, e, rnd.Next(2) == 0 ? m : -m);
                        }
                    }
                }
            }
            finally { ModPower.MontgomeryUpTo = saved; ModPower.RedcFrom = savedRedc; }
        }

        [TestMethod]
        public void ModPow_Edges()
        {
            var big = BigInteger.Pow(2, 521) - 1;            // a Mersenne prime
            BigInteger[] values = { 0, 1, -1, 2, -2, 3, 10, -10, big, -big, big + 1 };
            BigInteger[] exps = { 0, 1, 2, 3, 63, 64, 65, big - 2 };
            BigInteger[] mods = { 1, -1, 2, 3, 7, 8, 1UL << 63, ulong.MaxValue, (BigInteger)ulong.MaxValue + 1, big, -big, big * 2, BigInteger.Pow(2, 640) };
            foreach (var v in values)
                foreach (var e in exps)
                    foreach (var m in mods)
                        CheckModPow(v, e, m);
            // Fermat: a^(p-1) = 1 mod p
            Assert.IsTrue(FullInt.ModPow(3, (FullInt)(big - 1), (FullInt)big).IsOne);
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.ModPow(2, -1, 5));
            Assert.ThrowsException<DivideByZeroException>(() => FullInt.ModPow(2, 3, 0));
        }

        [TestMethod]
        public void ModPow_NegInverse()
        {
            var rnd = new Random(47);
            for (int i = 0; i < 1000; i++)
            {
                ulong m = ((ulong)rnd.Next() << 33 | (ulong)rnd.Next() << 2 | (ulong)rnd.Next(4)) | 1;
                Assert.AreEqual(ulong.MaxValue, m * ModPower.NegInverse(m), $"{m}");   // m·(-m^-1) = -1
            }
        }

        private static void CheckDigits(BigInteger v)
        {
            long expected = BigInteger.Abs(v).ToString().Length;
            Assert.AreEqual(expected, ((FullInt)v).GetDecimalDigitCount(), $"{v}");
        }

        [TestMethod]
        public void GetDecimalDigitCount_AsBigInteger()
        {
            CheckDigits(0);
            for (int k = 0; k <= 2100; k++)   // around every power of 10: the exact comparison, cached and not
            {
                var p = BigInteger.Pow(10, k);
                CheckDigits(p); CheckDigits(-p); CheckDigits(p + 1);
                if (k > 0) { CheckDigits(p - 1); CheckDigits(-(p - 1)); }
            }
            for (int b = 1; b <= 4200; b++)   // around every power of 2
            {
                var p = BigInteger.One << b;
                CheckDigits(p); CheckDigits(p - 1); CheckDigits(p + 1);
            }
            var rnd = new Random(20261221);
            for (int i = 0; i < 3000; i++) CheckDigits(RandomBig(rnd, i < 2500 ? 40 : 600));
            // leading zero words in the array (the in-place API leaves them)
            var r = new FullInt(1);
            FullInt.Multiply(r, (FullInt)BigInteger.Pow(10, 60), (FullInt)BigInteger.Pow(10, 60));
            FullInt.Divide(r, r, (FullInt)BigInteger.Pow(10, 100));
            Assert.AreEqual(21, r.GetDecimalDigitCount());
        }

        private static void CheckSqrt(BigInteger v)
        {
            var (s, r) = FullInt.IntegerSqrtRem((FullInt)v);
            BigInteger bs = (BigInteger)s, br = (BigInteger)r;
            Assert.IsTrue(bs * bs <= v && v < (bs + 1) * (bs + 1), $"sqrt({v}) = {bs}");
            Assert.AreEqual(v - bs * bs, br, $"remainder of {v}");
            Assert.AreEqual(bs, (BigInteger)FullInt.IntegerSqrt((FullInt)v), "IntegerSqrt");
            Assert.AreEqual(br.IsZero, FullInt.IsPerfectSquare((FullInt)v), $"IsPerfectSquare({v})");
        }

        [TestMethod]
        public void IntegerSqrt_ByDefinition()
        {
            for (int v = 0; v <= 5000; v++) CheckSqrt(v);
            var rnd = new Random(1223);
            for (int i = 0; i < 1500; i++)
            {
                var k = BigInteger.Abs(RandomBig(rnd, i < 1300 ? 20 : 400));
                CheckSqrt(k * k);
                CheckSqrt(k * k - 1 < 0 ? 0 : k * k - 1);
                CheckSqrt(k * k + 1);
                CheckSqrt(k * k + 2 * k);   // the largest with root k
                CheckSqrt(BigInteger.Abs(RandomBig(rnd, i < 1300 ? 40 : 800)));
            }
            for (int b = 1; b <= 1300; b++)
            {
                var p = BigInteger.One << b;
                CheckSqrt(p); CheckSqrt(p - 1); CheckSqrt(p + 1);
            }
            Assert.IsFalse(FullInt.IsPerfectSquare((FullInt)(-4)));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.IntegerSqrt((FullInt)(-1)));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.IntegerSqrtRem((FullInt)(-1)));
        }

        private static void CheckExtendedGcd(BigInteger a, BigInteger b)
        {
            var (g, x, y) = FullInt.ExtendedGcd((FullInt)a, (FullInt)b);
            BigInteger bg = (BigInteger)g, bx = (BigInteger)x, by = (BigInteger)y;
            Assert.AreEqual(BigInteger.GreatestCommonDivisor(a, b), bg, $"gcd({a}, {b})");
            Assert.AreEqual(bg, a * bx + b * by, $"Bezout({a}, {b})");
            if (b.IsZero) { Assert.AreEqual((BigInteger)a.Sign, bx); Assert.AreEqual(BigInteger.Zero, by); }
            else
            {
                var m = BigInteger.Abs(b) / bg;
                Assert.IsTrue(2 * bx > -m && 2 * bx <= m, $"canonical x {bx} for m {m}");
            }
            if (!bg.IsZero && !b.IsZero)
            {
                var mod = BigInteger.Abs(b);
                bool has = bg.IsOne;
                Assert.AreEqual(has || mod.IsOne, FullInt.TryModInverse((FullInt)a, (FullInt)b, out var inv), $"inverse exists {a} mod {b}");
                if (has || mod.IsOne)
                {
                    var bi = (BigInteger)inv;
                    Assert.IsTrue(bi.Sign >= 0 && bi < mod, "inverse range");
                    Assert.AreEqual(BigInteger.One % mod, ((a * bi) % mod + mod) % mod, $"inverse of {a} mod {b}");
                    Assert.AreEqual(bi, (BigInteger)FullInt.ModInverse((FullInt)a, (FullInt)b));
                }
                else Assert.ThrowsException<ArithmeticException>(() => FullInt.ModInverse((FullInt)a, (FullInt)b));
            }
        }

        [TestMethod]
        public void ExtendedGcd_ModInverse_ByDefinition()
        {
            for (int a = -30; a <= 30; a++)
                for (int b = -30; b <= 30; b++) CheckExtendedGcd(a, b);
            var rnd = new Random(1224);
            for (int i = 0; i < 1200; i++)
            {
                int words = i < 1000 ? 12 : 200;
                var a = RandomBig(rnd, words);
                var b = RandomBig(rnd, i % 4 == 0 ? 1 : words);
                CheckExtendedGcd(a, b);
                CheckExtendedGcd(b, a);
                var c = RandomBig(rnd, 3);
                CheckExtendedGcd(a * c, b * c);   // a common factor
            }
            BigInteger f0 = 0, f1 = 1;   // Fibonacci neighbours: the longest Euclid
            for (int i = 0; i < 3000; i++) { var t = f0 + f1; f0 = f1; f1 = t; if (i % 97 == 0) CheckExtendedGcd(f1, f0); }
            Assert.ThrowsException<DivideByZeroException>(() => FullInt.ModInverse((FullInt)3, (FullInt)0));
            Assert.ThrowsException<DivideByZeroException>(() => FullInt.TryModInverse((FullInt)3, (FullInt)0, out _));
        }

        private static BigInteger RootRef(BigInteger x, int n)   // by bisection on the magnitude
        {
            var ax = BigInteger.Abs(x);
            BigInteger lo = 0, hi = BigInteger.One << (ax.ToByteArray().Length * 8 + n - 1) / n + 1;
            while (lo < hi)
            {
                var mid = (lo + hi + 1) >> 1;
                if (BigInteger.Pow(mid, n) <= ax) lo = mid; else hi = mid - 1;
            }
            return x.Sign < 0 ? -lo : lo;
        }

        [TestMethod]
        public void IntegerRoot_IsPerfectPower_ByDefinition()
        {
            var rnd = new Random(1225);
            for (int n = 1; n <= 12; n++)
                for (int v = -300; v <= 300; v++)
                {
                    if (v < 0 && n % 2 == 0) continue;
                    var (r, rem) = FullInt.IntegerRootRem(v, n);
                    var want = RootRef(v, n);
                    Assert.AreEqual(want, (BigInteger)r, $"root({v}, {n})");
                    Assert.AreEqual(v - BigInteger.Pow(want, n), (BigInteger)rem, "remainder");
                }
            int[] degrees = { 3, 4, 5, 7, 10, 13, 64, 65, 200, 1000 };
            for (int i = 0; i < 400; i++)
            {
                var x = RandomBig(rnd, i < 350 ? 12 : 120);
                int n = degrees[i % degrees.Length];
                if (x.Sign < 0 && n % 2 == 0) x = -x;
                Assert.AreEqual(RootRef(x, n), (BigInteger)FullInt.IntegerRoot((FullInt)x, n), $"root of {x} degree {n}");
                var k = BigInteger.Abs(RandomBig(rnd, 3)) + 2;
                var p = BigInteger.Pow(k, n % 40 + 2);
                Assert.AreEqual(k, (BigInteger)FullInt.IntegerRoot((FullInt)p, n % 40 + 2), "exact power");
                Assert.AreEqual(k - 1, (BigInteger)FullInt.IntegerRoot((FullInt)(p - 1), n % 40 + 2), "below a power");
                Assert.IsTrue(FullInt.IsPerfectPower((FullInt)p), $"{k}^{n % 40 + 2}");
            }
            // long roots next to exact powers (each level of the precision doubling) and the remainder
            int[] near = { 3, 3, 4, 5, 7, 17 };
            for (int i = 0; i < 240; i++)
            {
                int n = near[i % near.Length];
                var k = BigInteger.Abs(RandomBig(rnd, 1 + i % 60)) + 2;
                var p = BigInteger.Pow(k, n);
                foreach (var x in new[] { p - 1, p, p + 1, p + k, p - k, p + BigInteger.Abs(RandomBig(rnd, 2)) % (n * BigInteger.Pow(k, n - 1)) })
                {
                    var (r, rem) = FullInt.IntegerRootRem((FullInt)x, n);
                    var want = x >= p ? k : k - 1;   // (k + 1)^n - k^n > n·k^(n-1) > every offset
                    Assert.AreEqual(want, (BigInteger)r, $"root degree {n} near {k}^{n}");
                    Assert.AreEqual(x - BigInteger.Pow(want, n), (BigInteger)rem, "remainder near a power");
                }
            }
            // IsPerfectPower against the definition on small values
            var powers = new System.Collections.Generic.HashSet<int> { 0, 1, -1 };
            for (int a = 2; a <= 200; a++)
                for (long v = (long)a * a, e = 2; v <= 40000; v *= a, e++) { powers.Add((int)v); if (e % 2 == 1) powers.Add((int)-v); }
            for (int v = -40000; v <= 40000; v++) Assert.AreEqual(powers.Contains(v), FullInt.IsPerfectPower(v), $"IsPerfectPower({v})");
            for (int i = 0; i < 200; i++)
            {
                var x = BigInteger.Abs(RandomBig(rnd, 20)) + 2;
                Assert.IsTrue(FullInt.IsPerfectPower((FullInt)(-BigInteger.Pow(x, 3))), "a negative cube");
                Assert.IsTrue(FullInt.IsPerfectPower((FullInt)(BigInteger.Pow(x, 2) << 64)), "a square times 2^64");
            }
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.IntegerRoot(8, 0));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.IntegerRoot(-8, 2));
        }

        private static int JacobiRef(BigInteger a, int n)   // n odd > 0: Legendre symbols by Euler's criterion
        {
            int result = 1, m = n;
            for (int p = 3; m > 1; p += 2)
            {
                while (m % p == 0)
                {
                    m /= p;
                    var r = BigInteger.ModPow(((a % p) + p) % p, (p - 1) / 2, p);
                    result *= r.IsZero ? 0 : r.IsOne ? 1 : -1;
                }
            }
            return result;
        }

        [TestMethod]
        public void JacobiSymbol_AsDefinition()
        {
            for (int n = 1; n < 400; n += 2)
                for (int a = -300; a <= 300; a++)
                    Assert.AreEqual(JacobiRef(a, n), FullInt.JacobiSymbol(a, n), $"({a}/{n})");
            var rnd = new Random(1226);
            var p = (BigInteger.One << 127) - 1;   // a prime: Euler's criterion
            for (int i = 0; i < 300; i++)
            {
                var a = RandomBig(rnd, 30);
                var e = BigInteger.ModPow(((a % p) + p) % p, (p - 1) / 2, p);
                Assert.AreEqual(e.IsZero ? 0 : e.IsOne ? 1 : -1, FullInt.JacobiSymbol((FullInt)a, (FullInt)p), "Euler");
                var n = BigInteger.Abs(RandomBig(rnd, 20)) | 1;
                var b = RandomBig(rnd, 20);
                Assert.AreEqual(FullInt.JacobiSymbol((FullInt)a, (FullInt)n) * FullInt.JacobiSymbol((FullInt)b, (FullInt)n),
                                FullInt.JacobiSymbol((FullInt)(a * b), (FullInt)n), "multiplicative");
            }
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.JacobiSymbol(3, 4));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.JacobiSymbol(3, -5));
        }

        // the binary algorithm on BigInteger: the factors 2 out, the reciprocity law
        private static int JacobiBinary(BigInteger a, BigInteger n)
        {
            a %= n;
            if (a.Sign < 0) a += n;
            int r = 1;
            while (!a.IsZero)
            {
                while (a.IsEven)
                {
                    a >>= 1;
                    int m = (int)(n & 7);
                    if (m == 3 || m == 5) r = -r;
                }
                var t = a; a = n; n = t;
                if ((a & 3) == 3 && (n & 3) == 3) r = -r;
                a %= n;
            }
            return n.IsOne ? r : 0;
        }

        // the Lehmer steps: long operands of every shape - consecutive Fibonacci numbers (all
        // quotients 1), common factors, n - 1, powers of 2, x ≡ 2 mod 4, a short x under a long n;
        // and Euler's criterion on the prime 2^521 - 1
        [TestMethod]
        public void JacobiSymbol_LongOperands()
        {
            void Check(BigInteger a, BigInteger n, string what)
            {
                if (n.IsEven) n += 1;
                Assert.AreEqual(JacobiBinary(a, n), FullInt.JacobiSymbol((FullInt)a, (FullInt)n), what);
            }
            using var settings = TestSettingsLock.Take();   // the thresholds are global
            int savedEuclid = Gcd.JacobiEuclidFrom, savedDouble = Gcd.JacobiDoubleFrom;
            var rnd = new Random(2212);
            try
            {
            for (int way = 0; way < 3; way++)   // along Euclid's sequence in two halves, in one; the linear steps
            {
            Gcd.JacobiEuclidFrom = way < 2 ? 2 : int.MaxValue;
            Gcd.JacobiDoubleFrom = way == 0 ? 3 : int.MaxValue;
            BigInteger f0 = 1, f1 = 2;
            for (int i = 0; i < 2500; i++)
            {
                var f2 = f0 + f1; f0 = f1; f1 = f2;
                if (i % 5 != 0) continue;
                Check(f0, f1, "Fibonacci");
                Check(f0 << 3, f1, "Fibonacci 8x");
                Check(f0 << 1, f1, "Fibonacci 2x");
            }
            for (int i = 0; i < 300; i++)
            {
                // just over 128 bits (the second half's window nearly the whole numbers), and two words
                var top = BigInteger.One << (128 + rnd.Next(8));
                var m = (top + RandomPositive(rnd, 2)) | 1;
                Check((top >> rnd.Next(3)) + RandomPositive(rnd, 2), m, "129 bits");
                Check(RandomPositive(rnd, 3) % m, m, "129 bits, x mod n");
                var m2 = RandomPositive(rnd, 2) | 1;
                Check(RandomPositive(rnd, 2), m2, "two words");
                Check(RandomPositive(rnd, 1) << rnd.Next(64), m2, "two words, x even");
            }
            for (int i = 0; i < 600; i++)
            {
                int w = 2 + rnd.Next(40);
                var n = RandomPositive(rnd, w) | 1;
                var k = RandomPositive(rnd, 1 + rnd.Next(3)) | 1;
                Check(RandomBig(rnd, 45), n, "long");
                Check(RandomPositive(rnd, w / 2 + 1) * k, (RandomPositive(rnd, w / 2 + 1) | 1) * k, "common factor");
                Check(n - 1, n, "n - 1");
                Check(BigInteger.One << rnd.Next(2600), n, "power of 2");
                Check(RandomPositive(rnd, w) * 2 % n, n, "even");
                Check(RandomPositive(rnd, 1), n, "short x");
                Check(((n >> 1) | 3) - 1, n, "2 mod 4");
            }
            }
            }
            finally
            {
                Gcd.JacobiEuclidFrom = savedEuclid;
                Gcd.JacobiDoubleFrom = savedDouble;
            }
            var p = (BigInteger.One << 521) - 1;
            for (int i = 0; i < 100; i++)
            {
                var a = RandomBig(rnd, 12);
                var e = BigInteger.ModPow(((a % p) + p) % p, (p - 1) / 2, p);
                Assert.AreEqual(e.IsZero ? 0 : e.IsOne ? 1 : -1, FullInt.JacobiSymbol((FullInt)a, (FullInt)p), "Euler 2^521 - 1");
            }
        }

        [TestMethod]
        public void IsProbablePrime_Known()
        {
            const int N = 2_000_000;
            var composite = new bool[N];
            composite[0] = composite[1] = true;
            for (int i = 2; (long)i * i < N; i++) if (!composite[i]) for (int j = i * i; j < N; j += i) composite[j] = true;
            for (int v = 0; v < N; v++) Assert.AreEqual(!composite[v], FullInt.IsProbablePrime(v), $"{v}");
            int[] pseudo = { 2047, 3277, 4033, 4681, 8321, 15841, 29341, 42799, 49141, 52633, 65281, 74665, 80581, 85489, 88357, 90751,
                             5459, 5777, 10877, 16109, 18971, 22499, 24569, 25199, 40309, 58519, 75077, 97439,
                             561, 1105, 1729, 2465, 2821, 6601, 8911, 41041, 825265 };
            foreach (var v in pseudo) if (v > 1) Assert.IsFalse(FullInt.IsProbablePrime(v), $"{v}");
            Assert.IsFalse(FullInt.IsProbablePrime(3215031751L), "a strong pseudoprime to 2, 3, 5, 7");
            Assert.IsFalse(FullInt.IsProbablePrime(FullInt.Parse("318665857834031151167461")), "a strong pseudoprime to the bases 2 to 37 (two words): the Lucas test");
            foreach (int e in new[] { 61, 89, 107, 127, 521, 607, 1279 })
                Assert.IsTrue(FullInt.IsProbablePrime((FullInt)((BigInteger.One << e) - 1)), $"M{e}");
            foreach (int e in new[] { 67, 257, 1031 })
                Assert.IsFalse(FullInt.IsProbablePrime((FullInt)((BigInteger.One << e) - 1)), $"2^{e} - 1");
            var m127 = (BigInteger.One << 127) - 1;
            Assert.IsFalse(FullInt.IsProbablePrime((FullInt)(m127 * ((BigInteger.One << 89) - 1))), "a product of two primes");
            Assert.IsFalse(FullInt.IsProbablePrime((FullInt)(m127 * m127)), "a square of a prime");
            Assert.IsTrue(FullInt.IsProbablePrime((FullInt)m127, 10), "rounds");
            Assert.IsFalse(FullInt.IsProbablePrime(-7));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.IsProbablePrime(7, -1));
            // the next prime: against stepping
            var rnd = new Random(1227);
            for (int i = 0; i < 200; i++)
            {
                var v = BigInteger.Abs(RandomBig(rnd, i < 150 ? 2 : 6));
                var next = (BigInteger)FullInt.NextProbablePrime((FullInt)v);
                Assert.IsTrue(next > v && FullInt.IsProbablePrime((FullInt)next), $"next after {v}");
                for (var c = v + 1; c < next; c++) Assert.IsFalse(FullInt.IsProbablePrime((FullInt)c), $"{c} skipped");
            }
            Assert.AreEqual(new BigInteger(2), (BigInteger)FullInt.NextProbablePrime(-5));
            Assert.AreEqual(new BigInteger(3), (BigInteger)FullInt.NextProbablePrime(2));
            Assert.AreEqual(new BigInteger(1_000_003), (BigInteger)FullInt.NextProbablePrime(1_000_000));
        }

        [TestMethod]
        public void Factorial_Binomial_AsBigInteger()
        {
            BigInteger f = 1;
            for (int n = 0; n <= 1500; n++)
            {
                if (n > 0) f *= n;
                if (n < 300 || n % 37 == 0) Assert.AreEqual(f, (BigInteger)FullInt.Factorial(n), $"{n}!");
            }
            for (int n = 0; n <= 120; n++)
            {
                BigInteger c = 1;
                for (int k = 0; k <= n; k++)
                {
                    Assert.AreEqual(c, (BigInteger)FullInt.Binomial(n, k), $"C({n}, {k})");
                    c = c * (n - k) / (k + 1);
                }
                Assert.AreEqual(BigInteger.Zero, (BigInteger)FullInt.Binomial(n, n + 1));
                Assert.AreEqual(BigInteger.Zero, (BigInteger)FullInt.Binomial(n, -1));
            }
            var big = (BigInteger.One << 200) + 12345;
            BigInteger cb = 1;
            for (int k = 0; k <= 40; k++)
            {
                Assert.AreEqual(cb, (BigInteger)FullInt.Binomial((FullInt)big, k), $"C(2^200 + 12345, {k})");
                cb = cb * (big - k) / (k + 1);
            }
            Assert.AreEqual((BigInteger)FullInt.Binomial(1000, 400), (BigInteger)FullInt.Binomial(1000, 600));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.Factorial(-1));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.Binomial(-1, 0));
        }

        [TestMethod]
        public void HalfGcd_AtTheShippedThresholds()
        {
            // the half gcd as it runs for users (from 384 words, no threshold moved): gcd, extended
            // gcd and Jacobi on 400-1500-word operands
            var rnd = new Random(2301);
            foreach (int words in new[] { 400, 700, 1500 })
            {
                var a = RandomPositive(rnd, words);
                var c = RandomPositive(rnd, words / 3);
                var b = RandomPositive(rnd, words - 5);
                foreach (var (x, y) in new[] { (a, b), (a * c, b * c), (a, a - RandomPositive(rnd, 3)) })
                {
                    var g = BigInteger.GreatestCommonDivisor(x, y);
                    Assert.AreEqual(g, (BigInteger)FullInt.GreatestCommonDivisor((FullInt)x, (FullInt)y), $"gcd {words}");
                    var (fg, fx, fy) = FullInt.ExtendedGcd((FullInt)x, (FullInt)y);
                    Assert.AreEqual(g, (BigInteger)fg, $"ExtendedGcd gcd {words}");
                    Assert.AreEqual(g, x * (BigInteger)fx + y * (BigInteger)fy, $"Bezout {words}");
                }
                var n = b.IsEven ? b + 1 : b;
                Assert.AreEqual(JacobiBinary(a, n), FullInt.JacobiSymbol((FullInt)a, (FullInt)n), $"Jacobi {words}");
            }
        }

        [TestMethod]
        public void ModPow_AndPrimes_KernelLengths()
        {
            // the Montgomery kernels' lengths n = 2 (mod 4) above 2 (the ADX kernel's entry into its
            // unrolled loop) and the Lucas test on moduli from 24 words
            var rnd = new Random(2302);
            foreach (int words in new[] { 6, 10, 14, 18, 22, 26, 30 })
                for (int i = 0; i < 4; i++)
                {
                    var m = RandomPositive(rnd, words) | BigInteger.One | (BigInteger.One << (64 * words - 1));
                    var x = RandomPositive(rnd, words + 1) % m;
                    var e = RandomPositive(rnd, 2);
                    Assert.AreEqual(BigInteger.ModPow(x, e, m), (BigInteger)FullInt.ModPow((FullInt)x, (FullInt)e, (FullInt)m), $"ModPow {words} words");
                }
            foreach (int words in new[] { 24, 25, 31 })
            {
                var p = (BigInteger)FullInt.NextProbablePrime((FullInt)RandomPositive(rnd, words));
                Assert.AreEqual(BigInteger.One, BigInteger.ModPow(3, p - 1, p), $"Fermat 3, {words} words");
                Assert.AreEqual(BigInteger.One, BigInteger.ModPow(7, p - 1, p), $"Fermat 7, {words} words");
                var q = (BigInteger)FullInt.NextProbablePrime((FullInt)RandomPositive(rnd, 13));
                Assert.IsFalse(FullInt.IsProbablePrime((FullInt)(p * q)), $"composite {words} words");
                Assert.IsTrue(FullInt.IsProbablePrime((FullInt)p, 8), $"prime with rounds {words} words");
            }
            var m2203 = (BigInteger.One << 2203) - 1;   // a Mersenne prime of 35 words
            Assert.IsTrue(FullInt.IsProbablePrime((FullInt)m2203));
            Assert.IsFalse(FullInt.IsProbablePrime((FullInt)(m2203 + 2)));
        }

        [TestMethod]
        public void SharedCaches_ManyThreads()
        {
            // the caches shared between threads (powers of 10 and 5, the prepared reciprocals, the
            // sieve) give every thread the single-threaded answers
            var rnd = new Random(2303);
            var inputs = new FullInt[24];
            for (int i = 0; i < inputs.Length; i++) inputs[i] = (FullInt)RandomPositive(rnd, 40 + 120 * (i % 6));   // up to 640 words: ToString by halves
            int[] ks = { 25, 1100, 1300, 2500, 9000 };
            string Work(int i)
            {
                var x = inputs[i];
                var sb = new System.Text.StringBuilder();
                sb.Append(x.ToString().Length).Append(' ').Append(x.GetDecimalDigitCount());
                foreach (int k in ks)
                    sb.Append(' ').Append(FullInt.DivideByPow10(x, k, RoundingMode.HalfEven).GetHashCode())
                      .Append(' ').Append(FullInt.MultiplyByPow10(x, k % 2000).GetHashCode());
                sb.Append(' ').Append(FullInt.GreatestCommonDivisor(x, inputs[(i + 1) % inputs.Length]).GetHashCode());
                if (i % 6 == 0) sb.Append(' ').Append(FullInt.IsProbablePrime(x | 1));   // short ones: a test is a long power
                return sb.ToString();
            }
            var expected = new string[inputs.Length];
            for (int i = 0; i < inputs.Length; i++) expected[i] = Work(i);
            var got = new string[inputs.Length * 4];
            System.Threading.Tasks.Parallel.For(0, got.Length, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 8 },
                j => got[j] = Work(j % inputs.Length));
            for (int j = 0; j < got.Length; j++) Assert.AreEqual(expected[j % inputs.Length], got[j], $"thread result {j}");
        }

        [TestMethod]
        public void Bits_AsBigIntegerOperators()
        {
            // TestBit / SetBit / ClearBit / FlipBit in two's complement: as (v >> i) & 1, v | 2^i,
            // v & ~2^i, v ^ 2^i with BigInteger (negative values: infinitely many ones on top)
            var rnd = new Random(2304);
            var values = new System.Collections.Generic.List<BigInteger> { 0, 1, -1, 2, -2, long.MinValue, ulong.MaxValue, -(BigInteger.One << 64), (BigInteger.One << 64) - 1 };
            for (int i = 0; i < 60; i++) values.Add(RandomBig(rnd, 1 + i % 5));
            foreach (var v in values)
            {
                var f = (FullInt)v;
                foreach (long index in new long[] { 0, 1, 5, 63, 64, 65, 127, 128, 200, 333 })
                {
                    var p = BigInteger.One << (int)index;
                    Assert.AreEqual(((v >> (int)index) & 1) != 0, FullInt.TestBit(f, index), $"TestBit({v}, {index})");
                    Assert.AreEqual(v | p, (BigInteger)FullInt.SetBit(f, index), $"SetBit({v}, {index})");
                    Assert.AreEqual(v & ~p, (BigInteger)FullInt.ClearBit(f, index), $"ClearBit({v}, {index})");
                    Assert.AreEqual(v ^ p, (BigInteger)FullInt.FlipBit(f, index), $"FlipBit({v}, {index})");
                }
                Assert.AreEqual(v, (BigInteger)f, "the argument kept");
            }
            Assert.AreEqual(false, FullInt.TestBit(5, long.MaxValue));
            Assert.AreEqual(true, FullInt.TestBit(-5, long.MaxValue));
            var five = new FullInt(5);
            Assert.IsFalse(ReferenceEquals(five, FullInt.SetBit(five, 0)), "a copy, not the argument");
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.TestBit(5, -1));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.SetBit(5, -1));
            Assert.ThrowsException<OverflowException>(() => FullInt.SetBit(5, int.MaxValue));
        }

        [TestMethod]
        public void GmpFunctions_AsReference()
        {
            var rnd = new Random(2305);
            // DivExact: (a·b) / b, signs, factors of 2, one word and long divisors
            for (int i = 0; i < 400; i++)
            {
                var a = RandomBig(rnd, 1 + i % 40);
                var b = RandomBig(rnd, 1 + i % 7) << (i % 3 == 0 ? rnd.Next(130) : 0);
                if (b.IsZero) b = 3;
                Assert.AreEqual(a, (BigInteger)FullInt.DivExact((FullInt)(a * b), (FullInt)b), $"DivExact {i}");
            }
            Assert.ThrowsException<DivideByZeroException>(() => FullInt.DivExact(4, 0));
            // Kronecker: the Jacobi symbol for odd positive n; (a/2) by a mod 8; (a/-1) the sign; (a/0)
            for (int i = 0; i < 300; i++)
            {
                var a = RandomBig(rnd, 1 + i % 3);
                var n = BigInteger.Abs(RandomBig(rnd, 1 + i % 3)) | 1;
                Assert.AreEqual(JacobiBinary(((a % n) + n) % n, n), FullInt.KroneckerSymbol((FullInt)a, (FullInt)n), "Kronecker odd n");
                int two = a.IsEven ? 0 : (((int)(((a % 8) + 8) % 8)) is 1 or 7 ? 1 : -1);
                Assert.AreEqual(two * FullInt.KroneckerSymbol((FullInt)a, (FullInt)n), FullInt.KroneckerSymbol((FullInt)a, (FullInt)(2 * n)), "Kronecker 2n");
                int minus = a.Sign < 0 ? -1 : 1;
                Assert.AreEqual(minus * FullInt.KroneckerSymbol((FullInt)a, (FullInt)n), FullInt.KroneckerSymbol((FullInt)a, (FullInt)(-n)), "Kronecker -n");
            }
            Assert.AreEqual(1, FullInt.KroneckerSymbol(-1, 0));
            Assert.AreEqual(0, FullInt.KroneckerSymbol(2, 0));
            Assert.AreEqual(0, FullInt.KroneckerSymbol(0, 0));
            Assert.AreEqual(-1, FullInt.KroneckerSymbol(3, 2));   // 3 = 3 mod 8
            // PrevProbablePrime against a sieve below 20 000, and from long values
            var isPrime = new bool[20001];
            for (int i = 2; i <= 20000; i++) isPrime[i] = true;
            for (int i = 2; i * i <= 20000; i++) if (isPrime[i]) for (int j = i * i; j <= 20000; j += i) isPrime[j] = false;
            for (int x = 3; x <= 20000; x++)
            {
                int want = x - 1;
                while (!isPrime[want]) want--;
                Assert.AreEqual(want, (int)FullInt.PrevProbablePrime(x), $"Prev({x})");
            }
            for (int i = 0; i < 80; i++)   // against stepping down
            {
                var x = (FullInt)BigInteger.Abs(RandomBig(rnd, 1 + i % 8)) + 10;
                var p = FullInt.PrevProbablePrime(x);
                Assert.IsTrue(p < x && FullInt.IsProbablePrime(p), "Prev long");
                for (var c = p + 1; c < x; c += 1) Assert.IsFalse(FullInt.IsProbablePrime(c), $"{c} skipped going down");
            }
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.PrevProbablePrime(2));
            // Fibonacci and Lucas against the recurrences; F(2n) = F(n)·L(n) far out
            BigInteger f0 = 0, f1 = 1, l0 = 2, l1 = 1;
            for (int n = 0; n <= 600; n++)
            {
                Assert.AreEqual(f0, (BigInteger)FullInt.Fibonacci(n), $"F({n})");
                Assert.AreEqual(l0, (BigInteger)FullInt.Lucas(n), $"L({n})");
                (f0, f1) = (f1, f0 + f1);
                (l0, l1) = (l1, l0 + l1);
            }
            foreach (int n in new[] { 10_000, 77_777, 1 << 20 })
                Assert.AreEqual(FullInt.Fibonacci(2 * n), FullInt.Fibonacci(n) * FullInt.Lucas(n), $"F(2·{n})");
            // Primorial against the sieve
            BigInteger prim = 1;
            for (int n = 0; n <= 3000; n++)
            {
                if (n <= 20000 && n >= 2 && isPrime[n]) prim *= n;
                if (n % 37 == 0 || n < 40) Assert.AreEqual(prim, (BigInteger)FullInt.Primorial(n), $"Primorial({n})");
            }
            // RemoveFactor: m·f^k with f not dividing m
            for (int i = 0; i < 200; i++)
            {
                var f = RandomBig(rnd, 1 + i % 2);
                if (BigInteger.Abs(f) <= 1) f = 6;
                if (i % 10 == 0) f = BigInteger.One << (1 + i % 7);   // powers of two: the shift
                var m = RandomBig(rnd, 1 + i % 4);
                if (m.IsZero) m = 7;
                while ((m % f).IsZero) m += 1;
                int k = rnd.Next(0, i % 5 == 0 ? 70 : 6);
                var (v, c) = FullInt.RemoveFactor((FullInt)(m * BigInteger.Pow(f, k)), (FullInt)f);
                Assert.AreEqual(k, c, $"RemoveFactor count {i}");
                Assert.AreEqual(m, (BigInteger)v, $"RemoveFactor value {i}");
            }
            Assert.AreEqual((new FullInt(0), 0L), FullInt.RemoveFactor(0, 5));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.RemoveFactor(8, 1));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.RemoveFactor(8, -1));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.RemoveFactor(8, 0));
            // the rounded remainders, divisibility, the Hamming distance
            foreach (var mode in new[] { RoundingMode.Floor, RoundingMode.Ceiling, RoundingMode.Down, RoundingMode.HalfEven, RoundingMode.Up })
                for (int i = 0; i < 100; i++)
                {
                    var a = RandomBig(rnd, 1 + i % 5);
                    var b = RandomBig(rnd, 1 + i % 3);
                    if (b.IsZero) b = -5;
                    var (q, r) = FullInt.DivRem((FullInt)a, (FullInt)b, mode);
                    Assert.AreEqual((BigInteger)FullInt.Divide((FullInt)a, (FullInt)b, mode), (BigInteger)q, "DivRem(mode) quotient");
                    Assert.AreEqual(a, (BigInteger)q * b + (BigInteger)r, "DivRem(mode) identity");
                    Assert.AreEqual((BigInteger)r, (BigInteger)FullInt.Remainder((FullInt)a, (FullInt)b, mode), "Remainder(mode)");
                }
            for (int i = 0; i < 300; i++)
            {
                var b = RandomBig(rnd, 1 + i % 3) << (i % 4 == 0 ? 70 : 0);
                if (b.IsZero) b = 3;
                var a = i % 2 == 0 ? b * RandomBig(rnd, 1 + i % 4) : RandomBig(rnd, 1 + i % 6);
                Assert.AreEqual((a % b).IsZero, FullInt.IsDivisible((FullInt)a, (FullInt)b), $"IsDivisible {i}");
                var c = RandomBig(rnd, 1 + i % 4);
                if (a.Sign < 0 == c.Sign < 0 || (a.IsZero && c.Sign >= 0))
                {
                    var x = a ^ c;
                    long bits = 0;
                    foreach (var by in x.ToByteArray()) for (int t = by; t != 0; t &= t - 1) bits++;
                    if (x.Sign < 0) continue;
                    Assert.AreEqual(bits, FullInt.HammingDistance((FullInt)a, (FullInt)c), $"HammingDistance {i}");
                }
            }
            Assert.IsTrue(FullInt.IsDivisible(0, 0) && !FullInt.IsDivisible(5, 0) && FullInt.IsDivisible(0, 7));
            Assert.AreEqual(long.MaxValue, FullInt.HammingDistance(5, -5));
        }
    }
}
