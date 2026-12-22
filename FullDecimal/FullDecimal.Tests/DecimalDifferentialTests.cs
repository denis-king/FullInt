using System.Globalization;

namespace FullNumerics.DecimalTests;

/// <summary>
/// Differential tests against System.Decimal where its results are exact (design D17): the
/// conversion and the text form of every decimal, + − × whose decimal result kept the exact scale,
/// comparison and the hash. Random values of every size up to 96 bits and every scale 0..28.
/// </summary>
[TestClass]
public class DecimalDifferentialTests
{
    private const int Cases = 200_000;

    private static decimal RandomDecimal(Random rnd)
    {
        int bits = rnd.Next(0, 97);
        int lo = rnd.Next(int.MinValue, int.MaxValue), mid = rnd.Next(int.MinValue, int.MaxValue), hi = rnd.Next(int.MinValue, int.MaxValue);
        if (bits < 96) hi &= bits <= 64 ? 0 : (int)((1u << (bits - 64)) - 1);
        if (bits < 64) mid &= bits <= 32 ? 0 : (int)((1u << (bits - 32)) - 1);
        if (bits < 32) lo &= bits == 0 ? 0 : (int)((1u << bits) - 1);
        return new decimal(lo, mid, hi, rnd.Next(2) == 1, (byte)rnd.Next(0, 29));
    }

    private static int ScaleOf(decimal d) => (decimal.GetBits(d)[3] >> 16) & 0xFF;

    private static string Show(FullDecimal x) => VectorTests.Show(x);

    private static void CheckCanonical(FullDecimal x)
    {
        bool fits = FullInt.Abs(x.Mantissa).GetBitLength() <= 96;
        if (x.IsCompact != fits) Assert.Fail($"not canonical: {x} (compact {x.IsCompact})");
        if (x.IsZero && (x.IsNegative || x.Sign != 0)) Assert.Fail($"a signed zero: {Show(x)}");
    }

    [TestMethod]
    public void ConversionAndText()
    {
        var rnd = new Random(20261222);
        for (int i = 0; i < Cases; i++)
        {
            decimal d = RandomDecimal(rnd);
            FullDecimal x = d;
            string text = d.ToString(CultureInfo.InvariantCulture);
            Assert.AreEqual(ScaleOf(d), x.Scale, text);
            Assert.AreEqual(text.TrimStart('-'), x.ToString(CultureInfo.InvariantCulture).TrimStart('-'), "digits");
            if (d != 0) Assert.AreEqual(text, x.ToString(CultureInfo.InvariantCulture), "text");
            Assert.AreEqual(Show(x), Show(FullDecimal.Parse(text, CultureInfo.InvariantCulture)), "Parse");
            CheckCanonical(x);
        }
    }

    [TestMethod]
    public void ExactArithmetic()
    {
        var rnd = new Random(1222);
        int add = 0, mul = 0;
        for (int i = 0; i < Cases; i++)
        {
            decimal a = RandomDecimal(rnd), b = RandomDecimal(rnd);
            if (rnd.Next(4) == 0) b = new decimal((int)rnd.Next(0, 1000), 0, 0, rnd.Next(2) == 1, (byte)rnd.Next(0, 29));
            FullDecimal x = a, y = b;
            int sa = ScaleOf(a), sb = ScaleOf(b);
            try
            {
                decimal s = a + b, t = a - b;
                if (ScaleOf(s) == Math.Max(sa, sb) && s != 0) { Assert.AreEqual(Show(s), Show(x + y), $"{a} + {b}"); add++; }
                if (ScaleOf(t) == Math.Max(sa, sb) && t != 0) Assert.AreEqual(Show(t), Show(x - y), $"{a} - {b}");
            }
            catch (OverflowException) { }
            try
            {
                decimal p = a * b;
                // decimal drops the scale of a zero product (stage 1a): only nonzero exact products
                if (sa + sb <= 28 && ScaleOf(p) == sa + sb && p != 0) { Assert.AreEqual(Show(p), Show(x * y), $"{a} * {b}"); mul++; }
            }
            catch (OverflowException) { }
            CheckCanonical(x + y);
            CheckCanonical(x - y);
            CheckCanonical(x * y);
            Assert.AreEqual(Math.Max(sa, sb), (x + y).Scale);
            Assert.AreEqual(sa + sb, (x * y).Scale);
        }
        Console.WriteLine($"exact sums compared: {add}, exact products: {mul}");
        Assert.IsTrue(add > Cases / 4 && mul > Cases / 10, "too few exact cases compared");
    }

    [TestMethod]
    public void CompareEqualsHash()
    {
        var rnd = new Random(2212);
        for (int i = 0; i < Cases; i++)
        {
            decimal a = RandomDecimal(rnd), b = rnd.Next(3) == 0 ? a : RandomDecimal(rnd);
            if (rnd.Next(5) == 0)
            {
                // the same value at a larger scale (trailing zeros), when decimal can hold it
                try { b = a * new decimal(1, 0, 0, false, (byte)rnd.Next(1, 10)) * 1; } catch (OverflowException) { }
                b = decimal.Round(b, 28);
            }
            FullDecimal x = a, y = b;
            int expected = Math.Sign(decimal.Compare(a, b));
            Assert.AreEqual(expected, FullDecimal.Compare(x, y), $"{a} <=> {b}");
            Assert.AreEqual(expected == 0, x == y, $"{a} == {b}");
            Assert.AreEqual(expected < 0, x < y);
            if (expected == 0) Assert.AreEqual(x.GetHashCode(), y.GetHashCode(), $"hash {a} {b}");
        }
    }
}
