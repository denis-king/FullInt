using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using FullNumerics;

namespace FullNumerics.Tests
{
    /// <summary>
    /// The public surface: bytes and words in both orders, BigInteger, the primitive types, the
    /// text formats, Parse, JSON, the operators that changed meaning (^ is XOR, ToString() is
    /// decimal). BigInteger is the reference; fixed seeds.
    /// </summary>
    [TestClass]
    public class FullIntApiTests
    {
        private static BigInteger RandomBig(Random rnd, int maxBytes)
        {
            var bytes = new byte[rnd.Next(1, maxBytes + 1)];
            rnd.NextBytes(bytes);
            int shape = rnd.Next(8);
            if (shape == 0) for (int i = 0; i < bytes.Length; i++) bytes[i] = 0xFF;
            else if (shape == 1) { Array.Clear(bytes, 0, bytes.Length); bytes[bytes.Length - 1] = 0x80; }
            else if (shape == 2) { Array.Clear(bytes, 0, bytes.Length); bytes[bytes.Length - 1] = (byte)rnd.Next(256); }
            var v = BigCompat.FromUnsignedLittleEndian(bytes);
            return rnd.Next(2) == 0 ? -v : v;
        }

        // BigInteger.ToByteArray(isUnsigned, isBigEndian) for net48 as well
        private static byte[] Expected(BigInteger v, bool isUnsigned, bool isBigEndian)
        {
            var b = v.ToByteArray();   // signed, little-endian, the fewest bytes
            if (isUnsigned && b.Length > 1 && b[b.Length - 1] == 0) b = b.Take(b.Length - 1).ToArray();
            if (isBigEndian) Array.Reverse(b);
            return b;
        }

        // the short ToString path (in C#, up to DecimalConversion.ShortWords words) and the kernel's
        // on both sides of it: around 10^(19k) (a lower 19-digit chunk all zeros, or with leading
        // zeros), around 2^(64k), both signs; every result against BigInteger
        [TestMethod]
        public void ToString_AroundChunkAndWordEdges_MatchBigInteger()
        {
            var values = new System.Collections.Generic.List<BigInteger>();
            for (int k = 1; k <= 12; k++)
            {
                var p10 = BigInteger.Pow(10, 19 * k);
                var p2 = BigInteger.One << (64 * k);
                foreach (var b in new[] { p10, p2, p10 * 7 + 3, p10 * (BigInteger.Pow(10, 18) + 1) })
                    for (int d = -2; d <= 2; d++) values.Add(b + d);
                values.Add(p2 * 12345 + p10);
            }
            var rnd = new Random(31);
            for (int i = 0; i < 3000; i++)
            {
                var bytes = new byte[2 + rnd.Next(i < 2900 ? 80 : 1200)];   // the last ones long: the leaves
                rnd.NextBytes(bytes);
                bytes[bytes.Length - 1] = 0;   // non-negative (net48 has no isUnsigned)
                values.Add(new BigInteger(bytes));
            }
            using var settings = TestSettingsLock.Take();   // the thresholds are global
            int saved = DecimalConversion.ShortWords;
            try
            {
                foreach (int shortWords in new[] { 0, 8, 32 })   // the kernel; C# for short numbers and the leaves
                {
                    DecimalConversion.ShortWords = shortWords;
                    foreach (var v in values)
                        foreach (var x in new[] { v, -v })
                            Assert.AreEqual(x.ToString(), ((FullInt)x).ToString(), $"ShortWords {shortWords}: {x}");
                }
            }
            finally { DecimalConversion.ShortWords = saved; }
        }

        [TestMethod]
        public void Bytes_MatchBigInteger_AllFlags()
        {
            var rnd = new Random(11);
            for (int i = 0; i < 4000; i++)
            {
                var v = i < 3 ? new BigInteger(i - 1) : RandomBig(rnd, i % 10 == 0 ? 300 : 24);
                var f = (FullInt)v;
                foreach (bool be in new[] { false, true })
                {
                    var signed = f.ToByteArray(isBigEndian: be);
                    CollectionAssert.AreEqual(Expected(v, false, be), signed, $"{v} signed be={be}");
                    Assert.AreEqual(signed.Length, f.GetByteCount());
                    Assert.AreEqual(v.ToString(), new FullInt(signed, isBigEndian: be).ToString(), $"{v} back be={be}");

                    if (v.Sign >= 0)
                    {
                        var unsigned = f.ToByteArray(isUnsigned: true, isBigEndian: be);
                        CollectionAssert.AreEqual(Expected(v, true, be), unsigned, $"{v} unsigned be={be}");
                        Assert.AreEqual(v.ToString(), new FullInt(unsigned, isUnsigned: true, isBigEndian: be).ToString());
                    }
                    else
                    {
                        Assert.ThrowsException<OverflowException>(() => f.ToByteArray(isUnsigned: true, isBigEndian: be));
                    }

                    var dest = new byte[signed.Length + 3];
                    Assert.IsTrue(f.TryWriteBytes(dest, out int written, isBigEndian: be));
                    Assert.AreEqual(signed.Length, written);
                    CollectionAssert.AreEqual(signed, dest.Take(written).ToArray());
                    Assert.IsFalse(f.TryWriteBytes(new byte[signed.Length - 1], out written, isBigEndian: be));
                    Assert.AreEqual(0, written);
                }
            }
            Assert.IsTrue(new FullInt(ReadOnlySpan<byte>.Empty).IsZero);
            Assert.AreEqual("-1", new FullInt(new byte[] { 0xFF, 0xFF, 0xFF }).ToString());
            Assert.AreEqual("16777215", new FullInt(new byte[] { 0xFF, 0xFF, 0xFF }, isUnsigned: true).ToString());
            Assert.AreEqual("258", new FullInt(new byte[] { 0x01, 0x02 }, isBigEndian: true).ToString());
        }

        [TestMethod]
        public void Words_BothOrders_RoundTrip()
        {
            var rnd = new Random(12);
            for (int i = 0; i < 2000; i++)
            {
                var v = RandomBig(rnd, 200);
                var f = (FullInt)v;
                var lsf = f.ToWords(WordOrder.LeastSignificantFirst);
                var msf = f.ToWords(WordOrder.MostSignificantFirst);
                CollectionAssert.AreEqual(Enumerable.Reverse(lsf).ToArray(), msf);
                Assert.AreEqual(lsf.Length, f.GetWordCount());
                Assert.IsTrue(lsf.Length == 1 || lsf[lsf.Length - 1] != 0, "no leading zero words");

                // the words are the magnitude: Σ w[i]·2^(64i)
                BigInteger m = 0;
                for (int k = lsf.Length - 1; k >= 0; k--) m = (m << 64) + lsf[k];
                Assert.AreEqual(BigInteger.Abs(v), m);

                Assert.AreEqual(v, (BigInteger)FullInt.FromWords(lsf, WordOrder.LeastSignificantFirst, v.Sign < 0));
                Assert.AreEqual(v, (BigInteger)FullInt.FromWords(msf, WordOrder.MostSignificantFirst, v.Sign < 0));

                var dest = new ulong[lsf.Length];
                Assert.IsTrue(f.TryWriteWords(dest, out int n, WordOrder.MostSignificantFirst));
                CollectionAssert.AreEqual(msf, dest);
                Assert.IsFalse(f.TryWriteWords(new ulong[lsf.Length - 1], out n, WordOrder.LeastSignificantFirst));
            }
            Assert.IsTrue(FullInt.FromWords(ReadOnlySpan<ulong>.Empty, WordOrder.LeastSignificantFirst, true).IsZero);
            Assert.IsFalse(FullInt.FromWords(new ulong[] { 0, 0 }, WordOrder.LeastSignificantFirst, true).IsNegative, "-0 is 0");
            CollectionAssert.AreEqual(new ulong[] { 0 }, new FullInt().ToWords(WordOrder.LeastSignificantFirst));
            CollectionAssert.AreEqual(new ulong[] { 5, 1 },
                FullInt.FromWords(new ulong[] { 0, 0, 1, 5 }, WordOrder.MostSignificantFirst).ToWords(WordOrder.LeastSignificantFirst));
        }

        [TestMethod]
        public void BigInteger_BothWays()
        {
            var rnd = new Random(13);
            for (int i = 0; i < 3000; i++)
            {
                var v = RandomBig(rnd, i % 20 == 0 ? 2000 : 40);
                var f = (FullInt)v;
                Assert.AreEqual(v.ToString(), f.ToString());
                Assert.AreEqual(v, (BigInteger)f);
                Assert.IsTrue(f == (FullInt)v);
            }
            Assert.AreEqual(BigInteger.Zero, (BigInteger)new FullInt());
            Assert.IsTrue(((FullInt)BigInteger.Zero).IsZero);
        }

        [TestMethod]
        public void Primitives_ConvertAndOverflow()
        {
            foreach (long x in new[] { 0L, 1L, -1L, long.MaxValue, long.MinValue, int.MaxValue, int.MinValue, 1234567890123L })
            {
                FullInt f = x;
                Assert.AreEqual(x.ToString(), f.ToString());
                Assert.AreEqual(x, (long)f);
            }
            FullInt big = ulong.MaxValue;
            Assert.AreEqual(ulong.MaxValue, (ulong)big);
            Assert.ThrowsException<OverflowException>(() => (long)big);
            Assert.ThrowsException<OverflowException>(() => (ulong)new FullInt(-1));
            Assert.ThrowsException<OverflowException>(() => (long)(big + 1));
            Assert.ThrowsException<OverflowException>(() => (long)-(new FullInt(long.MaxValue) + 2));
            Assert.AreEqual(long.MinValue, (long)-(new FullInt(long.MaxValue) + 1));
            Assert.AreEqual(int.MinValue, (int)new FullInt(int.MinValue));
            Assert.ThrowsException<OverflowException>(() => (int)new FullInt(int.MaxValue + 1L));
            Assert.AreEqual(uint.MaxValue, (uint)new FullInt(uint.MaxValue));
            Assert.ThrowsException<OverflowException>(() => (uint)new FullInt(uint.MaxValue + 1L));

            byte b = 200; sbyte sb = -5; short s = -300; ushort us = 60000; uint ui = 4000000000;
            FullInt fb = b, fsb = sb, fs = s, fus = us, fui = ui;
            Assert.AreEqual("200 -5 -300 60000 4000000000", $"{fb} {fsb} {fs} {fus} {fui}");
        }

        [TestMethod]
        public void Formats()
        {
            var rnd = new Random(14);
            for (int i = 0; i < 500; i++)
            {
                var v = RandomBig(rnd, 64);
                var f = (FullInt)v;
                Assert.AreEqual(v.ToString(), f.ToString());
                Assert.AreEqual(v.ToString(), f.ToString("D"));
                Assert.AreEqual(v.ToString(), f.ToString((string?)null));
                Assert.AreEqual(v.ToString("D40"), f.ToString("D40"));
#if NET8_0_OR_GREATER
                // two's complement, as BigInteger (the "X" of .NET Framework's BigInteger is byte-wise)
                Assert.AreEqual(v.ToString("X"), f.ToString("X"));
                Assert.AreEqual(v.ToString("x"), f.ToString("x"));
                Assert.AreEqual(v.ToString("X70"), f.ToString("X70"));
                // binary from the hexadecimal: four bits a digit, then the fewest that keep the sign
                // (.NET 8's BigInteger "B" pads to 32-bit words; .NET 10's is this)
                string bits = string.Concat(v.ToString("X").Select(c => Convert.ToString(Convert.ToInt32(c.ToString(), 16), 2).PadLeft(4, '0')));
                int start = 0;
                while (start < bits.Length - 1 && bits[start] == bits[start + 1]) start++;
                Assert.AreEqual(bits.Substring(start), f.ToString("B"), $"B of {v}");
#endif
            }
            Assert.AreEqual("0", new FullInt().ToString("X"));
            Assert.AreEqual("0000", new FullInt().ToString("D4"));
            Assert.AreEqual("0FF", new FullInt(255).ToString("X"));
            Assert.AreEqual("F01", new FullInt(-255).ToString("X"));
            Assert.AreEqual("FF01", new FullInt(-255).ToString("X4"));
            Assert.AreEqual("F", new FullInt(-1).ToString("X"));
            Assert.AreEqual("80", new FullInt(-128).ToString("X"));
            Assert.AreEqual("011111111", new FullInt(255).ToString("B"));
            Assert.AreEqual("1", new FullInt(-1).ToString("B"));
            Assert.AreEqual("11111110", new FullInt(-2).ToString("B8"));
            Assert.ThrowsException<FormatException>(() => new FullInt(1).ToString("Q"));
            Assert.AreEqual("Dx", new FullInt(1).ToString("Dx", CultureInfo.InvariantCulture), "not a letter and digits: a custom format, all literal");
            Assert.AreEqual("-12", string.Format("{0}", new FullInt(-12)));
            Assert.AreEqual("0ff", $"{new FullInt(255):x}");
        }

        [TestMethod]
        public void Parse_ValidAndInvalid()
        {
            Assert.AreEqual("123", FullInt.Parse("123").ToString());
            Assert.AreEqual("-123", FullInt.Parse("-123").ToString());
            Assert.AreEqual("123", FullInt.Parse("+123").ToString());
            Assert.AreEqual("42", FullInt.Parse("  42 ").ToString());
            Assert.AreEqual("255", FullInt.Parse("0FF", NumberStyles.HexNumber).ToString());
            Assert.AreEqual("17", FullInt.Parse("017").ToString(), "leading zeros: decimal, no octal");
            Assert.AreEqual("-8", FullInt.Parse("-008").ToString());
            Assert.AreEqual("0", FullInt.Parse("000").ToString());
            string longText = "9" + new string('0', 5000);
            Assert.AreEqual(longText, FullInt.Parse(longText).ToString());

            // "0x": not BigInteger's (hexadecimal: NumberStyles.HexNumber)
            foreach (var bad in new[] { "", " ", "-", "+", "12a", "1 2", "0x", "0xFF", "-0xff", "0xG", "--1", "1.5", "1e5", "٣", "\u00a05" })
            {
                Assert.ThrowsException<FormatException>(() => FullInt.Parse(bad), $"'{bad}'");
                Assert.IsFalse(FullInt.TryParse(bad, out var r), $"'{bad}'");
                Assert.IsTrue(r.IsZero);
            }
            Assert.IsFalse(FullInt.TryParse(null, out _));
            Assert.ThrowsException<ArgumentNullException>(() => FullInt.Parse(null!));
            Assert.IsTrue(FullInt.TryParse("-77", out var ok));
            Assert.AreEqual(-77L, (long)ok);
            Assert.IsFalse(FullInt.Parse("-0").IsNegative, "-0 is 0");
            Assert.IsFalse(FullInt.TryParse("+-1", out _));
            // the plain fast path takes each culture's own signs: against BigInteger in every culture
            foreach (var culture in CultureInfo.GetCultures(CultureTypes.AllCultures))
            {
                var nfi = culture.NumberFormat;
                foreach (var text in new[] { nfi.NegativeSign + "123", nfi.PositiveSign + "0042", " " + nfi.NegativeSign + "9" + new string('0', 40) + " ", "-5", "+5" })
                {
                    bool want = System.Numerics.BigInteger.TryParse(text, NumberStyles.Integer, culture, out var b);
                    bool got = FullInt.TryParse(text, NumberStyles.Integer, culture, out var f);
                    Assert.AreEqual(want, got, $"'{text}' in {culture.Name}");
                    if (want) Assert.AreEqual(b, (System.Numerics.BigInteger)f, $"'{text}' in {culture.Name}");
                }
            }
        }

        [TestMethod]
        public void Operators_XorPowDivRemCompare()
        {
            var rnd = new Random(15);
            for (int i = 0; i < 1000; i++)
            {
                var x = RandomBig(rnd, 40);
                var y = RandomBig(rnd, 40);
                FullInt fx = (FullInt)x, fy = (FullInt)y;
                Assert.AreEqual(x ^ y, (BigInteger)(fx ^ fy), "^ is XOR");
                Assert.AreEqual(x.CompareTo(y), Math.Sign(fx.CompareTo(fy)));
                Assert.AreEqual(x.Sign, fx.Sign);
                Assert.AreEqual(x.IsEven, fx.IsEven);
                if (!y.IsZero)
                {
                    var q = FullInt.DivRem(fx, fy, out var r);
                    Assert.AreEqual(BigInteger.DivRem(x, y, out var br), (BigInteger)q);
                    Assert.AreEqual(br, (BigInteger)r);
                }
            }
            Assert.AreEqual(BigInteger.Pow(-7, 33), (BigInteger)FullInt.Pow(-7, 33));
            Assert.IsTrue(FullInt.Pow(5, 0).IsOne);
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => FullInt.Pow(2, -1));
            Assert.ThrowsException<DivideByZeroException>(() => FullInt.DivRem(1, 0, out _));
            Assert.AreEqual("5", FullInt.Abs(-5).ToString());
            Assert.AreEqual("-5", FullInt.Negate(5).ToString());
            Assert.AreEqual("9", FullInt.Max(3, 9).ToString());
            Assert.AreEqual("3", FullInt.Min(3, 9).ToString());
            Assert.AreEqual(1, new FullInt(1).CompareTo((object?)null));
            Assert.ThrowsException<ArgumentException>(() => new FullInt(1).CompareTo("1"));
            Assert.AreNotSame(FullInt.Zero, FullInt.Zero, "fresh objects: the in-place API may write into a result");
            Assert.IsTrue(FullInt.MinusOne.IsNegative && FullInt.One.IsOne && FullInt.Zero.IsZero);
            var sorted = new[] { 5, -3, 0, 100, -100 }.Select(v => new FullInt(v)).OrderBy(v => v).Select(v => v.ToString());
            Assert.AreEqual("-100 -3 0 5 100", string.Join(" ", sorted));
        }

#if NET5_0_OR_GREATER
        private sealed class Holder
        {
            public FullInt? Value { get; set; }
        }

        [TestMethod]
        public void Json_StringOut_StringOrNumberIn()
        {
            var big = FullInt.Parse("-123456789012345678901234567890");
            string json = System.Text.Json.JsonSerializer.Serialize(new Holder { Value = big });
            Assert.AreEqual("{\"Value\":\"-123456789012345678901234567890\"}", json);
            Assert.AreEqual(big, System.Text.Json.JsonSerializer.Deserialize<Holder>(json)!.Value);
            Assert.AreEqual(big, System.Text.Json.JsonSerializer.Deserialize<Holder>("{\"Value\":-123456789012345678901234567890}")!.Value);
            Assert.IsNull(System.Text.Json.JsonSerializer.Deserialize<Holder>("{\"Value\":null}")!.Value);
            Assert.ThrowsException<System.Text.Json.JsonException>(() => System.Text.Json.JsonSerializer.Deserialize<Holder>("{\"Value\":1.5}"));
            Assert.ThrowsException<System.Text.Json.JsonException>(() => System.Text.Json.JsonSerializer.Deserialize<Holder>("{\"Value\":\"abc\"}"));
            Assert.ThrowsException<System.Text.Json.JsonException>(() => System.Text.Json.JsonSerializer.Deserialize<Holder>("{\"Value\":true}"));
        }
#endif
    }
}
