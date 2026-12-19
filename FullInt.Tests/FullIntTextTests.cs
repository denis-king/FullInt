using System;
using System.Globalization;
using System.Numerics;
using FullNumerics;

namespace FullNumerics.Tests
{
    /// <summary>
    /// Text as BigInteger's: the formats, the number styles, the provider's signs, and the review's
    /// edge cases (a shift or rotation by int.MinValue, MaxNumber / MinNumber, FullInt to FullInt
    /// conversions). Comparisons with BigInteger itself on .NET 8+ (.NET Framework's BigInteger has
    /// older rules); fixed expected values on both target frameworks.
    /// </summary>
    [TestClass]
    public class FullIntTextTests
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // a minus-like sign, as sv-SE, nb-NO, fi-FI on ICU: the same on every framework
        private static NumberFormatInfo MinusSign()
        {
            var nfi = (NumberFormatInfo)Inv.NumberFormat.Clone();
            nfi.NegativeSign = "−";
            return nfi;
        }

        private static BigInteger RandomBig(Random rnd)
        {
            var bytes = new byte[rnd.Next(1, 40)];
            rnd.NextBytes(bytes);
            var v = new BigInteger(bytes);
            return rnd.Next(4) == 0 ? v % 100000 : v;
        }

        [TestMethod]
        public void Formats_AsBigInteger_InCultures()
        {
#if NET8_0_OR_GREATER
            string[] formats = { "", "G", "g", "R", "D", "G5", "D30", "X", "x", "X40", "N", "N0", "N3", "F", "F0", "F2", "C", "C0", "P", "P1", "E", "E0", "e3", "E30", "#,##0", "0000", "#,#.00;(#)" };
            string[] cultures = { "", "en-US", "de-DE", "fr-FR", "sv-SE", "hi-IN", "ar-SA", "fa-IR", "ja-JP", "de-CH", "ps-AF", "es-ES" };
            var rnd = new Random(31);
            foreach (var name in cultures)
            {
                var c = CultureInfo.GetCultureInfo(name);
                for (int i = 0; i < 40; i++)
                {
                    var b = RandomBig(rnd);
                    var f = (FullInt)b;
                    foreach (var format in formats)
                        Assert.AreEqual(b.ToString(format, c), f.ToString(format, c), $"'{format}' {name} {b}");
                    Assert.AreEqual(b.ToString(c), f.ToString(c));
                }
            }
            Assert.AreEqual(new BigInteger(995).ToString("E0", Inv), new FullInt(995).ToString("E0", Inv));   // rounds up: 1E+003
#endif
            Assert.AreEqual("-1,234,567.00", new FullInt(-1234567).ToString("N", Inv));
            Assert.AreEqual("-1.23E+006", new FullInt(-1234567).ToString("E2", Inv));
            Assert.AreEqual("1E+003", new FullInt(995).ToString("E0", Inv));
            Assert.AreEqual("(¤1,234,567)", new FullInt(-1234567).ToString("C0", Inv));
            Assert.AreEqual("99,500.00 %", new FullInt(995).ToString("P", Inv));
            Assert.AreEqual("-0001234567", new FullInt(-1234567).ToString("G10", Inv), "G with a precision: as D (BigInteger)");
            Assert.ThrowsException<FormatException>(() => new FullInt(1).ToString("E1000000000"));
        }

        [TestMethod]
        public void ProviderSigns_RoundTrip()
        {
            var nfi = MinusSign();
            var f = new FullInt(-5);
            Assert.AreEqual("−5", f.ToString(nfi));
            Assert.AreEqual("−5", f.ToString("D", nfi));
            Assert.AreEqual("-5", FullInt.Parse(f.ToString(nfi), nfi).ToString(Inv));
            Assert.AreEqual("-5", FullInt.Parse("-5", nfi).ToString(Inv), "a minus-like sign takes '-' too");
            Assert.IsTrue(FullInt.TryParse("-5".AsSpan(), NumberStyles.Integer, nfi, out var r));
            Assert.AreEqual(-5L, (long)r);

            var saved = CultureInfo.CurrentCulture;
            try
            {
                var culture = (CultureInfo)Inv.Clone();
                culture.NumberFormat = nfi;
                CultureInfo.CurrentCulture = culture;
                Assert.AreEqual("−5", f.ToString(), "ToString(): the current culture's sign, as BigInteger");
                Assert.AreEqual(-5L, (long)FullInt.Parse("-5"));
                Assert.IsTrue(FullInt.TryParse("-5".AsSpan(), out r));
                Assert.AreEqual(-5L, (long)FullInt.Parse(f.ToString()));
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }

        [TestMethod]
        public void NumberStyles_AsBigInteger()
        {
            void Is(string expected, string s, NumberStyles style) =>
                Assert.AreEqual(expected, FullInt.Parse(s, style, Inv).ToString(Inv), $"[{s}] {style}");
            void Format(string s, NumberStyles style)
            {
                Assert.ThrowsException<FormatException>(() => FullInt.Parse(s, style, Inv), $"[{s}] {style}");
                Assert.IsFalse(FullInt.TryParse(s, style, Inv, out var r));
                Assert.IsTrue(r.IsZero);
            }

            Is("1000", "1,000", NumberStyles.Number);
            Is("1000", "1,,000", NumberStyles.Number);
            Is("1", "1.0", NumberStyles.Number);
            Is("0", ".0", NumberStyles.Number);
            Is("-5", "5-", NumberStyles.Number);
            Is("-5", "(5)", NumberStyles.Any);
            Is("1000", "1e3", NumberStyles.Float);
            Is("1000", "1E+3", NumberStyles.Float);
            Is("12", "120e-1", NumberStyles.Float);
            Is("0", "0e1000000000", NumberStyles.Float);
            Is("5", " 5 ", NumberStyles.Integer);
            Is("5", "5\0", NumberStyles.Integer);
            Is("-12", "(¤12)", NumberStyles.Currency);
            Is("0", "-0", NumberStyles.Integer);
            Format("1.5", NumberStyles.Number);
            Format("12e-1", NumberStyles.Float);
            Format("1.0", NumberStyles.Integer);
            Format(" 5", NumberStyles.Integer);
            Format("5\0 ", NumberStyles.Integer);
            Format("- 5", NumberStyles.Integer);
            Format("(5", NumberStyles.Any);
            Format(",100", NumberStyles.Number);
            Assert.ThrowsException<OverflowException>(() => FullInt.Parse("1e1000000000", NumberStyles.Float, Inv));
            Assert.IsFalse(FullInt.TryParse("1e1000000000", NumberStyles.Float, Inv, out _));

            // two's complement: hexadecimal and binary
            Is("-1", "F", NumberStyles.HexNumber);
            Is("15", "0F", NumberStyles.HexNumber);
            Is("128", "080", NumberStyles.HexNumber);
            Is("-129", " F7F ", NumberStyles.HexNumber);
            Is("6", "0110", (NumberStyles)0x403);   // AllowBinarySpecifier | white space
            Is("-2", "10", (NumberStyles)0x400);
            Format("0x1", NumberStyles.HexNumber);
            Format("", NumberStyles.HexNumber);

            Assert.ThrowsException<ArgumentException>(() => FullInt.Parse("1", (NumberStyles)0x800, Inv));
            Assert.ThrowsException<ArgumentException>(() => FullInt.Parse("1", NumberStyles.HexNumber | NumberStyles.AllowLeadingSign, Inv));
            Assert.ThrowsException<ArgumentException>(() => FullInt.Parse("1", (NumberStyles)0x600, Inv));
            Assert.ThrowsException<ArgumentException>(() => FullInt.Parse("1", (NumberStyles)0x404, Inv));

#if NET8_0_OR_GREATER
            var rnd = new Random(32);
            foreach (var style in new[] { NumberStyles.Integer, NumberStyles.Number, NumberStyles.Float, NumberStyles.Currency, NumberStyles.Any })
                foreach (var name in new[] { "", "en-US", "de-DE", "sv-SE", "ar-SA", "hi-IN" })
                {
                    var c = CultureInfo.GetCultureInfo(name);
                    for (int i = 0; i < 30; i++)
                    {
                        var b = RandomBig(rnd);
                        foreach (var text in new[] { b.ToString("N0", c), b.ToString("C0", c), b.ToString("E40", c), b.ToString(c), b.ToString("F2", c) })
                        {
                            bool ok = BigInteger.TryParse(text, style, c, out var expected);
                            Assert.AreEqual(ok, FullInt.TryParse(text, style, c, out var actual), $"[{text}] {style} {name}");
                            if (ok) Assert.AreEqual(expected, (BigInteger)actual, $"[{text}] {style} {name}");
                        }
                    }
                }
#endif
        }

        [TestMethod]
        public void ShiftAndRotate_ByIntMinValue()
        {
            var x = (FullInt.One << 130) + 12345;   // 192 bits of two's complement
            Assert.IsTrue((x << int.MinValue).IsZero, "a right shift by 2^31");
            Assert.AreEqual(-1L, (long)(-x << int.MinValue));
            Assert.IsTrue((new FullInt() >> int.MinValue).IsZero);
            Assert.IsTrue((new FullInt() >>> int.MinValue).IsZero);
            var r = new FullInt();
            FullInt.ShiftLeft(r, x, int.MinValue);
            Assert.IsTrue(r.IsZero);
            // 2^31 mod 192 = 128
            Assert.AreEqual(FullInt.RotateLeft(x, 128), FullInt.RotateRight(x, int.MinValue));
            Assert.AreEqual(FullInt.RotateLeft(x, 191), FullInt.RotateRight(x, 1));
        }

#if NET8_0_OR_GREATER
        private static T MaxNumber<T>(T a, T b) where T : INumber<T> => T.MaxNumber(a, b);
        private static T MinNumber<T>(T a, T b) where T : INumber<T> => T.MinNumber(a, b);
        private static TTo Convert<TFrom, TTo>(TFrom v, int mode) where TFrom : INumberBase<TFrom> where TTo : INumberBase<TTo> =>
            mode == 0 ? TTo.CreateChecked(v) : mode == 1 ? TTo.CreateSaturating(v) : TTo.CreateTruncating(v);

        [TestMethod]
        public void GenericMath_CopiesAndIdentity()
        {
            FullInt a = 7, b = 3;
            var m = MaxNumber(a, b);
            Assert.IsFalse(ReferenceEquals(m, a));
            FullInt.Add(m, m, 1);
            Assert.AreEqual(7L, (long)a);
            Assert.IsFalse(ReferenceEquals(MinNumber(a, b), b));
            for (int mode = 0; mode < 3; mode++)
            {
                var c = Convert<FullInt, FullInt>(a, mode);
                Assert.AreEqual(a, c);
                Assert.IsFalse(ReferenceEquals(a, c));
            }
        }
#endif
    }
}
