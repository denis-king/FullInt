using System;
using System.Globalization;
using System.Numerics;
using FullNumerics;

namespace FullNumerics.Tests
{
    /// <summary>
    /// The BigInteger members added for parity (comparisons with long / ulong, conversions,
    /// constructors, Log, Clamp, CopySign, the magnitudes, the overloads), on both target
    /// frameworks (net48 runs the netstandard2.0 build: the same surface); and that nothing hands
    /// back an argument object (FullInt is mutable through the in-place API).
    /// </summary>
    [TestClass]
    public class FullIntParityTests
    {
        private static readonly BigInteger[] Edges =
        {
            0, 1, -1, 2, -2, 127, 128, 255, 256, -128, -129, 32767, -32768, 65535, 65536,
            int.MaxValue, int.MinValue, uint.MaxValue, long.MaxValue, long.MinValue, (BigInteger)long.MinValue - 1,
            ulong.MaxValue, (BigInteger)ulong.MaxValue + 1, -(BigInteger)ulong.MaxValue, BigInteger.Pow(2, 64), -BigInteger.Pow(2, 64),
            BigInteger.Pow(10, 40), -BigInteger.Pow(10, 40), BigInteger.Pow(2, 200) - 1,
        };

        private static FullInt F(BigInteger v) => (FullInt)v;

        [TestMethod]
        public void ComparisonsWithLongAndUlong_AgreeWithBigInteger()
        {
            long[] longs = { 0, 1, -1, 5, -5, long.MaxValue, long.MinValue, int.MinValue, 255 };
            ulong[] ulongs = { 0, 1, 5, ulong.MaxValue, long.MaxValue, (ulong)long.MaxValue + 1 };
            foreach (var b in Edges)
            {
                var f = F(b);
                foreach (long l in longs)
                {
                    Assert.AreEqual(Math.Sign(b.CompareTo(l)), Math.Sign(f.CompareTo(l)), $"{b} vs {l}");
                    Assert.AreEqual(b.Equals(l), f.Equals(l));
                    Assert.AreEqual(b == l, f == l); Assert.AreEqual(b != l, f != l);
                    Assert.AreEqual(l == b, l == f); Assert.AreEqual(l != b, l != f);
                    Assert.AreEqual(b < l, f < l); Assert.AreEqual(b <= l, f <= l);
                    Assert.AreEqual(b > l, f > l); Assert.AreEqual(b >= l, f >= l);
                    Assert.AreEqual(l < b, l < f); Assert.AreEqual(l <= b, l <= f);
                    Assert.AreEqual(l > b, l > f); Assert.AreEqual(l >= b, l >= f);
                }
                foreach (ulong u in ulongs)
                {
                    Assert.AreEqual(Math.Sign(b.CompareTo(u)), Math.Sign(f.CompareTo(u)), $"{b} vs {u}");
                    Assert.AreEqual(b.Equals(u), f.Equals(u));
                    Assert.AreEqual(b == u, f == u); Assert.AreEqual(u != b, u != f);
                    Assert.AreEqual(b < u, f < u); Assert.AreEqual(u <= b, u <= f);
                    Assert.AreEqual(b > u, f > u); Assert.AreEqual(u >= b, u >= f);
                }
            }
            FullInt? none = null;
            Assert.IsFalse(none == 0L); Assert.IsTrue(none != 0L); Assert.IsFalse(0UL == none);
        }

        [TestMethod]
        public void NarrowConversions_AgreeWithBigInteger()
        {
            foreach (var b in Edges)
            {
                var f = F(b);
                Same(() => (byte)b, () => (byte)f);
                Same(() => (sbyte)b, () => (sbyte)f);
                Same(() => (short)b, () => (short)f);
                Same(() => (ushort)b, () => (ushort)f);
                Same(() => (char)b, () => (char)f);
                Same(() => (long)checked((nint)(long)b), () => (long)(nint)f);
                Same(() => (ulong)checked((nuint)(ulong)b), () => (ulong)(nuint)f);
            }
            Assert.AreEqual((FullInt)65, (FullInt)'A');
            Assert.AreEqual((FullInt)(-7), (FullInt)(nint)(-7));
            Assert.AreEqual((FullInt)7UL, (FullInt)(nuint)7);
            Assert.AreEqual((FullInt)(-3), (FullInt)new Complex(-3.9, 0));
            Assert.ThrowsException<OverflowException>(() => (FullInt)new Complex(1, 1));
        }

        // the same value, or both throw OverflowException
        private static void Same<T>(Func<T> expected, Func<T> actual)
        {
            T e;
            try { e = expected(); }
            catch (OverflowException)
            {
                Assert.ThrowsException<OverflowException>(() => actual());
                return;
            }
            Assert.AreEqual(e, actual());
        }

        [TestMethod]
        public void Constructors_AgreeWithBigInteger()
        {
            double[] doubles = { 0, -0.0, 0.5, -0.5, 1.9, -1.9, 1e18, -1e300, double.MaxValue, 123456789.987 };
            foreach (var d in doubles)
            {
                Same(() => new BigInteger(d).ToString(), () => new FullInt(d).ToString());
                Same(() => new BigInteger((float)d).ToString(), () => new FullInt((float)d).ToString());   // float.MaxValue < double.MaxValue: both throw
            }
            Assert.ThrowsException<OverflowException>(() => new FullInt(double.NaN));
            Assert.ThrowsException<OverflowException>(() => new FullInt(float.PositiveInfinity));
            foreach (var m in new[] { 0m, 1.5m, -2.99m, decimal.MaxValue, decimal.MinValue, 79228162514264337593543950.335m })
                Assert.AreEqual(new BigInteger(m).ToString(), new FullInt(m).ToString(), $"{m}");
            foreach (var b in Edges)
                Assert.AreEqual(b.ToString(), new FullInt(b.ToByteArray()).ToString());
            Assert.ThrowsException<ArgumentNullException>(() => new FullInt((byte[])null!));
        }

#if NET8_0_OR_GREATER   // against the modern BigInteger (.NET Framework's names its generic-math-era overloads differently)
        [TestMethod]
        public void ParameterNames_AsBigInteger()
        {
            // a call with named arguments that compiles against BigInteger compiles against FullInt:
            // every public method with BigInteger's name and parameter types has its parameter names
            Type Map(Type t) =>
                t == typeof(FullInt) ? typeof(BigInteger)
                : t.IsByRef && t.GetElementType() == typeof(FullInt) ? typeof(BigInteger).MakeByRefType()
                : t;
            var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly;
            var wrong = new System.Collections.Generic.List<string>();
            int compared = 0;
            foreach (var m in typeof(FullInt).GetMethods(flags))
            {
                if (m.Name.StartsWith("op_", StringComparison.Ordinal)) continue;   // operators take no named arguments
                var ps = m.GetParameters();
                var types = Array.ConvertAll(ps, p => Map(p.ParameterType));
                var b = Array.Find(typeof(BigInteger).GetMethods(flags), c =>
                    c.Name == m.Name && c.IsStatic == m.IsStatic && c.ReturnType == Map(m.ReturnType) &&
                    System.Linq.Enumerable.SequenceEqual(Array.ConvertAll(c.GetParameters(), p => p.ParameterType), types));
                if (b == null) continue;
                compared++;
                var bp = b.GetParameters();
                for (int i = 0; i < ps.Length; i++)
                    if (ps[i].Name != bp[i].Name) wrong.Add($"{m.Name}: {ps[i].Name} (BigInteger: {bp[i].Name})");
            }
            Assert.IsTrue(compared > 50, $"compared {compared}");
            Assert.AreEqual(0, wrong.Count, string.Join("; ", wrong));
        }
#endif

        [TestMethod]
        public void Log_AgreesWithBigInteger()
        {
            double[] bases = { Math.E, 10, 2, 16, 0.5, 1, 0, double.PositiveInfinity, double.NaN, -2 };
            foreach (var b in Edges)
            {
                var f = F(b);
                Near(BigInteger.Log(b), FullInt.Log(f), $"Log({b})");
                Near(BigInteger.Log10(b), FullInt.Log10(f), $"Log10({b})");
                foreach (var bv in bases) Near(BigInteger.Log(b, bv), FullInt.Log(f, bv), $"Log({b}, {bv})");
            }
            var big = BigInteger.Pow(3, 5000);
            Near(BigInteger.Log(big), FullInt.Log(F(big)), "Log(3^5000)");
            // Pow of ±2^j is a shift: the same as BigInteger, and quick where squarings were not
            foreach (int j in new[] { 0, 1, 5, 63, 64, 65, 200 })
                foreach (int e in new[] { 0, 1, 2, 3, 7, 30 })
                    foreach (int sign in new[] { 1, -1 })
                    {
                        var b = sign * (BigInteger.One << j);
                        Assert.AreEqual(BigInteger.Pow(b, e), (BigInteger)FullInt.Pow((FullInt)b, e), $"({b})^{e}");
                    }
            Assert.AreEqual(int.MaxValue + 1L, FullInt.Pow(2, int.MaxValue).GetBitLength(), "2^int.MaxValue");
            Assert.ThrowsException<OverflowException>(() => FullInt.Pow(4, int.MaxValue));
            // powers of two in base 2 are exact (it was 63.00000000000001 for 2^63)
            for (int k = 0; k <= 3000; k++)
                Assert.AreEqual((double)k, FullInt.Log(FullInt.One << k, 2), $"Log(2^{k}, 2)");
        }

        private static void Near(double expected, double actual, string what)
        {
            if (double.IsNaN(expected) || double.IsInfinity(expected) || expected == 0)
            {
                Assert.AreEqual(expected, actual, what);
                return;
            }
            Assert.AreEqual(expected, actual, Math.Abs(expected) * 1e-13, what);
        }

        [TestMethod]
        public void ClampCopySignMagnitudes()
        {
            foreach (var x in Edges)
                foreach (var y in Edges)
                {
                    var fx = F(x); var fy = F(y);
                    var lo = BigInteger.Min(x, y); var hi = BigInteger.Max(x, y);
                    foreach (var v in new[] { lo - 1, lo, (lo + hi) / 2, hi, hi + 1 })
                        Assert.AreEqual(BigInteger.Min(BigInteger.Max(v, lo), hi).ToString(), FullInt.Clamp(F(v), F(lo), F(hi)).ToString());
                    var copy = y.Sign < 0 ? -BigInteger.Abs(x) : BigInteger.Abs(x);
                    Assert.AreEqual(copy.ToString(), FullInt.CopySign(fx, fy).ToString(), $"CopySign({x}, {y})");
                    int c = BigInteger.Abs(x).CompareTo(BigInteger.Abs(y));
                    var max = c > 0 ? x : c < 0 ? y : (x.Sign >= 0 ? x : y);
                    var min = c < 0 ? x : c > 0 ? y : (x.Sign < 0 ? x : y);
                    Assert.AreEqual(max.ToString(), FullInt.MaxMagnitude(fx, fy).ToString(), $"MaxMagnitude({x}, {y})");
                    Assert.AreEqual(min.ToString(), FullInt.MinMagnitude(fx, fy).ToString(), $"MinMagnitude({x}, {y})");
                }
            Assert.ThrowsException<ArgumentException>(() => FullInt.Clamp(1, 5, 4));
        }

        // a result in the in-place API must never be one of the arguments of an earlier call
        [TestMethod]
        public void ReturnedValues_AreNotTheArgumentObjects()
        {
            var a = F(BigInteger.Pow(10, 30)); var b = F(-5);
            var results = new[]
            {
                FullInt.Max(a, b), FullInt.Min(a, b), FullInt.Abs(a), +a, FullInt.Clamp(a, b, a),
                FullInt.CopySign(a, a), FullInt.MaxMagnitude(a, b), FullInt.MinMagnitude(a, b),
                FullInt.RotateLeft(a, 0), a >> 0,
            };
            foreach (var r in results)
            {
                Assert.IsFalse(ReferenceEquals(r, a) || ReferenceEquals(r, b));
                FullInt.Add(r, r, 1);
            }
            Assert.AreEqual(BigInteger.Pow(10, 30).ToString(), a.ToString());
            Assert.AreEqual("-5", b.ToString());
        }

        [TestMethod]
        public void Overloads_AndClassification()
        {
            foreach (var b in Edges)
            {
                var f = F(b);
                CollectionAssert.AreEqual(b.ToByteArray(), f.ToByteArray());
                Assert.AreEqual(b.ToString(CultureInfo.InvariantCulture), f.ToString(CultureInfo.InvariantCulture));
                Assert.AreEqual(b.IsPowerOfTwo, f.IsPowerOfTwo, $"IsPowerOfTwo({b})");
                Assert.AreEqual(b.IsEven, FullInt.IsEvenInteger(f));
                Assert.AreEqual(!b.IsEven, FullInt.IsOddInteger(f));
                Assert.AreEqual(b.Sign >= 0, FullInt.IsPositive(f));
                Assert.AreEqual(b.Sign < 0, FullInt.IsNegative(f));   // the C# 14 static next to the property
                Assert.AreEqual((b + 7).ToString(), FullInt.Add(f, 7).ToString());
                Assert.AreEqual((b - 7).ToString(), FullInt.Subtract(f, 7).ToString());
                Assert.AreEqual((b * 7).ToString(), FullInt.Multiply(f, 7).ToString());
                Assert.AreEqual((b / 7).ToString(), FullInt.Divide(f, 7).ToString());
                Assert.AreEqual((b % 7).ToString(), FullInt.Remainder(f, 7).ToString());
                var (q, r) = FullInt.DivRem(f, 7);
                Assert.AreEqual((b / 7).ToString(), q.ToString()); Assert.AreEqual((b % 7).ToString(), r.ToString());
                // the members that used to be .NET 7+ only
                Assert.AreEqual(b.Sign > 0 && b.IsPowerOfTwo, FullInt.IsPow2(f));
                string s = b.ToString();
                Assert.AreEqual(s, FullInt.Parse(s, NumberStyles.Integer).ToString());
                Assert.AreEqual(s, FullInt.Parse(s.AsSpan()).ToString());
                Assert.IsTrue(FullInt.TryParse(s.AsSpan(), out var p)); Assert.AreEqual(s, p.ToString());
                string hex = b.ToString("X");
                Assert.AreEqual(BigInteger.Parse(hex, NumberStyles.HexNumber).ToString(), FullInt.Parse(hex, NumberStyles.HexNumber).ToString(), hex);
            }
            Assert.AreEqual("3", FullInt.PopCount(7).ToString());
            Assert.AreEqual("4", FullInt.TrailingZeroCount(16).ToString());
            Assert.AreEqual("9", FullInt.Log2(1000).ToString());
            Assert.AreEqual("2", ((FullInt)8 >>> 2).ToString());
            Assert.ThrowsException<ArgumentNullException>(() => FullInt.Parse(null!, NumberStyles.Integer));
        }
    }
}
