#if NET8_0_OR_GREATER
using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace FullNumerics.DecimalTests;

/// <summary>
/// Stage 10: generic math (the same generic code on decimal and FullDecimal agrees by value where
/// decimal holds the values), IFloatingPoint's parts, the conversions by mode, the constants, and
/// System.Text.Json.
/// </summary>
[TestClass]
public class GenericMathTests
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static FullDecimal D(string s) => FullDecimal.Parse(s, Inv);

    // ---- generic code, written once

    private static T Sum<T>(IEnumerable<T> values) where T : INumber<T>
    {
        T s = T.Zero;
        foreach (var v in values) s += v;
        return s;
    }

    private static T Product<T>(IEnumerable<T> values) where T : INumber<T>
    {
        T p = T.One;
        foreach (var v in values) p *= v;
        return p;
    }

    private static string Describe<T>(T x, T y) where T : IFloatingPoint<T>, ISignedNumber<T>
    {
        // values compared through decimal text of the value (scale aside: decimal and FullDecimal keep
        // different trailing zeros in Round)
        string V(T v) => decimal.Parse(v.ToString(null, Inv)!, NumberStyles.Float, Inv).ToString("G29", Inv);
        return string.Join("|", new[]
        {
            V(x + y), V(x - y), V(x * y), V(T.Abs(x)), V(T.Max(x, y)), V(T.Min(x, y)), V(T.MaxMagnitude(x, y)),
            V(T.MinMagnitude(x, y)), V(T.Clamp(x, -T.One, T.One)), V(T.CopySign(x, y)), T.Sign(x).ToString(Inv),
            T.IsInteger(x).ToString(), T.IsEvenInteger(x).ToString(), T.IsOddInteger(x).ToString(), T.IsNegative(x).ToString(),
            T.IsPositive(x).ToString(), T.IsZero(x).ToString(), V(T.Floor(x)), V(T.Ceiling(x)), V(T.Truncate(x)),
            V(T.Round(x)), V(T.Round(x, 2)), V(T.Round(x, MidpointRounding.AwayFromZero)), V(T.Round(x, 1, MidpointRounding.ToZero)),
            V(x % (y == T.Zero ? T.One : y)), (x < y).ToString(), (x == y).ToString(), x.CompareTo(y).ToString(Inv),
            V(T.CreateChecked(12345)), V(T.CreateChecked(-7L)), V(T.CreateChecked(0.1)), V(T.CreateChecked(2.5m)),
            V(T.Parse("-12.50", NumberStyles.Number, Inv)), V(T.Parse("1e3".AsSpan(), NumberStyles.Float, Inv)),
            long.CreateChecked(T.Truncate(x)).ToString(Inv), int.CreateSaturating(x * T.CreateChecked(1e9)).ToString(Inv),
            decimal.CreateChecked(x).ToString(Inv),
        });
    }

    private static string Increments<T>(T x) where T : INumber<T>
    {
        T a = x;
        a++;
        T b = x;
        b--;
        return a.ToString(null, Inv) + " " + b.ToString(null, Inv);
    }

    [TestMethod]
    public void SameGenericCode_DecimalAndFullDecimal()
    {
        var rnd = new Random(10001);
        for (int i = 0; i < 4000; i++)
        {
            decimal x = new decimal(rnd.Next(), rnd.Next(0, 3), 0, rnd.Next(2) == 0, (byte)rnd.Next(0, 6));
            decimal y = i % 7 == 0 ? x : new decimal(rnd.Next(), 0, 0, rnd.Next(2) == 0, (byte)rnd.Next(0, 6));
            if (i % 50 == 0) y = 0m;
            if (i % 31 == 0) x = Math.Round(x);
            FullDecimal fx = x, fy = y;
            Assert.AreEqual(Describe(x, y), Describe(fx, fy), $"{x} {y}");
            Assert.AreEqual(Increments(x), Increments(fx), $"++ {x}");
        }
        var list = Enumerable.Range(1, 30).Select(k => new decimal(k * 37, 0, 0, false, 2)).ToList();
        Assert.AreEqual(Sum(list), (decimal)Sum(list.Select(v => (FullDecimal)v)));
        Assert.AreEqual(Product(list.Take(8)), (decimal)Product(list.Take(8).Select(v => (FullDecimal)v)));
    }

    [TestMethod]
    public void BeyondDecimal_GenericCodeKeepsEveryDigit()
    {
        // the product of 40 values with 4 digits each has 160 digits: decimal would round, FullDecimal does not
        var values = Enumerable.Range(1, 40).Select(k => new FullDecimal(1000 + k * 7, 3)).ToList();
        FullDecimal p = Product(values);
        FullDecimal check = FullDecimal.One;
        foreach (var v in values) check *= v;
        Assert.AreEqual(check, p);
        Assert.AreEqual(120, p.Scale);
    }

    [TestMethod]
    public void FloatingPointParts_AndConstants()
    {
        static (int, byte[], int, FullInt) Parts<T>(T v) where T : IFloatingPoint<T>
        {
            var e = new byte[v.GetExponentByteCount()];
            Assert.IsTrue(v.TryWriteExponentBigEndian(e, out int ew));
            var le = new byte[v.GetExponentByteCount()];
            Assert.IsTrue(v.TryWriteExponentLittleEndian(le, out _));
            CollectionAssert.AreEqual(Enumerable.Reverse(e).ToArray(), le);
            var s = new byte[v.GetSignificandByteCount()];
            Assert.IsTrue(v.TryWriteSignificandBigEndian(s, out int sw));
            return (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(e), s, v.GetSignificandBitLength(), new FullInt(s, isUnsigned: true, isBigEndian: true));
        }
        foreach (var t in new[] { "0", "1.50", "-123.456", "1E+30", "-9.99E-200", "123456789012345678901234567890123456789" })
        {
            var x = D(t);
            var (exp, _, bits, sig) = Parts(x);
            Assert.AreEqual(-x.Scale, exp, t);
            Assert.AreEqual(FullInt.Abs(x.Mantissa), sig, t);
            Assert.AreEqual(FullInt.Abs(x.Mantissa).GetBitLength(), (long)bits, t);
        }
        Assert.AreEqual(FullDecimal.Pi(19), Pi<FullDecimal>());
        Assert.AreEqual(FullDecimal.E(19), E<FullDecimal>());
        Assert.AreEqual("6.283185307179586477", Tau<FullDecimal>().ToString(Inv));
        Assert.AreEqual(10, Radix<FullDecimal>());
        Assert.AreEqual(FullDecimal.MinusOne, NegativeOne<FullDecimal>());
    }

    private static T Pi<T>() where T : IFloatingPointConstants<T> => T.Pi;
    private static T E<T>() where T : IFloatingPointConstants<T> => T.E;
    private static T Tau<T>() where T : IFloatingPointConstants<T> => T.Tau;
    private static int Radix<T>() where T : INumberBase<T> => T.Radix;
    private static T NegativeOne<T>() where T : ISignedNumber<T> => T.NegativeOne;

    [TestMethod]
    public void Conversions_ByMode()
    {
        var big = D("1E+30");
        var frac = D("-123.987");
        Assert.AreEqual(-123, int.CreateChecked(frac));
        Assert.ThrowsException<OverflowException>(() => int.CreateChecked(big));
        Assert.AreEqual(int.MaxValue, int.CreateSaturating(big));
        Assert.AreEqual(int.MinValue, int.CreateSaturating(-big));
        Assert.AreEqual((int)(long)(FullInt.Parse("1000000000000000000000000000000", Inv) & 0xFFFFFFFF), int.CreateTruncating(big));
        Assert.AreEqual((byte)0, byte.CreateSaturating(frac));
        Assert.AreEqual(FullInt.Parse("1000000000000000000000000000000", Inv), FullInt.CreateChecked(big));
        Assert.AreEqual(BigInteger.Parse("-123"), BigInteger.CreateChecked(frac));
        Assert.AreEqual(1e30, double.CreateChecked(big));
        Assert.ThrowsException<OverflowException>(() => decimal.CreateChecked(D("1E+40")));
        Assert.AreEqual(decimal.MaxValue, decimal.CreateSaturating(D("1E+40")));
        Assert.AreEqual(decimal.MinValue, decimal.CreateSaturating(D("-1E+40")));
        Assert.AreEqual(D("0.1"), FullDecimal.CreateChecked(0.1));
        Assert.AreEqual(D("0.1"), FullDecimal.CreateChecked(0.1f));
        Assert.AreEqual(D("2.5"), FullDecimal.CreateChecked((Half)2.5));
        Assert.AreEqual(D("170141183460469231731687303715884105727"), FullDecimal.CreateChecked(Int128.MaxValue));
        Assert.AreEqual(Int128.MinValue, (Int128)FullDecimal.CreateChecked(Int128.MinValue));
        Assert.AreEqual(D("12345678901234567890123"), FullDecimal.CreateChecked(BigInteger.Parse("12345678901234567890123")));
        Assert.ThrowsException<OverflowException>(() => FullDecimal.CreateChecked(double.NaN));
        Assert.ThrowsException<OverflowException>(() => FullDecimal.CreateSaturating(double.PositiveInfinity));
        Assert.AreEqual(D("1.5"), FullDecimal.CreateTruncating(1.5m));
    }

    [TestMethod]
    public void Increments_KeepTheScale()
    {
        var x = D("1.50");
        x++;
        Assert.AreEqual("2.50", x.ToString(Inv));
        x--;
        x--;
        Assert.AreEqual("0.50", x.ToString(Inv));
    }

    private sealed class Order
    {
        public FullDecimal Price { get; set; }
        public FullDecimal[] Lines { get; set; } = Array.Empty<FullDecimal>();
        public Dictionary<FullDecimal, string> Rates { get; set; } = new();
    }

    [TestMethod]
    public void Json()
    {
        var order = new Order { Price = D("19.90"), Lines = new[] { D("1E+3"), D("-0.000001"), D("123456789012345678901234567890.5") }, Rates = new() { [D("0.25")] = "quarter" } };
        string json = JsonSerializer.Serialize(order);
        Assert.AreEqual("{\"Price\":\"19.90\",\"Lines\":[\"1E\\u002B3\",\"0.000001\",\"123456789012345678901234567890.5\"],\"Rates\":{\"0.25\":\"quarter\"}}".Replace("\"0.000001\"", "\"-0.000001\""), json);
        var back = JsonSerializer.Deserialize<Order>(json)!;
        Assert.AreEqual("19.90", back.Price.ToString(Inv));
        CollectionAssert.AreEqual(order.Lines.Select(v => v.ToString(Inv)).ToArray(), back.Lines.Select(v => v.ToString(Inv)).ToArray());
        Assert.AreEqual("quarter", back.Rates[D("0.25")]);
        // numbers are read too, with the scale as written
        var n = JsonSerializer.Deserialize<Order>("{\"Price\":19.90,\"Lines\":[1e-3, -5, 0.10]}")!;
        Assert.AreEqual("19.90", n.Price.ToString(Inv));
        Assert.AreEqual("0.001|-5|0.10", string.Join("|", n.Lines.Select(v => v.ToString(Inv))));
        Assert.ThrowsException<JsonException>(() => JsonSerializer.Deserialize<FullDecimal>("true"));
        Assert.ThrowsException<JsonException>(() => JsonSerializer.Deserialize<FullDecimal>("\"12,5\""));
        Assert.ThrowsException<JsonException>(() => JsonSerializer.Deserialize<FullDecimal>("\"abc\""));
        // the round trip keeps value and scale for any value
        var rnd = new Random(10002);
        for (int i = 0; i < 2000; i++)
        {
            FullInt m = (FullInt)rnd.NextInt64() * rnd.NextInt64() * (rnd.Next(2) == 0 ? 1 : -1);
            var v = new FullDecimal(m, rnd.Next(-2000, 2000));
            var r = JsonSerializer.Deserialize<FullDecimal>(JsonSerializer.Serialize(v));
            Assert.AreEqual(v.Mantissa, r.Mantissa);
            Assert.AreEqual(v.Scale, r.Scale);
        }
    }
}
#endif
