using System.Globalization;
using System.Text;
using System.Text.Json;

namespace FullNumerics.DecimalTests;

/// <summary>
/// Q17: System.Text.Json on every target (net48 through the netstandard2.0 build) and the binary form
/// (ToByteArray / TryWriteBytes / the constructor from bytes); the fixed bytes are in bytes.txt.
/// </summary>
[TestClass]
public class SerializationTests
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static FullDecimal D(string s) => FullDecimal.Parse(s, Inv);

    internal static string Hex(byte[] bytes)
    {
        var sb = new StringBuilder(bytes.Length * 2);
        foreach (byte b in bytes) sb.Append(b.ToString("x2", Inv));
        return sb.ToString();
    }

    internal static byte[] FromHex(string hex)
    {
        var r = new byte[hex.Length / 2];
        for (int i = 0; i < r.Length; i++) r[i] = byte.Parse(hex.Substring(2 * i, 2), NumberStyles.HexNumber, Inv);
        return r;
    }

    private static FullDecimal RandomValue(Random rnd)
    {
        FullInt m = 0;
        int words = rnd.Next(4) == 0 ? rnd.Next(1, 40) : rnd.Next(1, 3);
        for (int i = 0; i < words; i++) m = (m << 32) + (uint)rnd.Next() * 2 + (uint)rnd.Next(2);
        if (rnd.Next(3) == 0) m >>= rnd.Next(0, 64);
        if (rnd.Next(2) == 0) m = -m;
        int scale = rnd.Next(4) == 0 ? rnd.Next(-FullDecimal.MaxScale, FullDecimal.MaxScale) : rnd.Next(-40, 40);
        return new FullDecimal(m, scale);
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
        Assert.AreEqual("{\"Price\":\"19.90\",\"Lines\":[\"1E\\u002B3\",\"-0.000001\",\"123456789012345678901234567890.5\"],\"Rates\":{\"0.25\":\"quarter\"}}", json);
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
            var v = RandomValue(rnd);
            var r = JsonSerializer.Deserialize<FullDecimal>(JsonSerializer.Serialize(v));
            Assert.AreEqual(v.Mantissa, r.Mantissa);
            Assert.AreEqual(v.Scale, r.Scale);
        }
    }

    [TestMethod]
    public void Bytes()
    {
        Assert.AreEqual("049600", Hex(D("1.50").ToByteArray()));
        Assert.AreEqual("05ff", Hex(D("-1E+3").ToByteArray()));
        Assert.AreEqual("0400", Hex(D("0.00").ToByteArray()));
        // a span too short: false, nothing written
        var x = D("123.456");
        var small = new byte[x.GetByteCount() - 1];
        Assert.IsFalse(x.TryWriteBytes(small, out int w));
        Assert.AreEqual(0, w);
        Assert.IsTrue(small.All(b => b == 0));
        // the round trip keeps value, scale and the canonical form; the count is exact
        var rnd = new Random(10003);
        for (int i = 0; i < 20000; i++)
        {
            var v = RandomValue(rnd);
            byte[] b = v.ToByteArray();
            Assert.AreEqual(v.GetByteCount(), b.Length);
            var buffer = new byte[b.Length + 3];
            Assert.IsTrue(v.TryWriteBytes(buffer, out int written));
            Assert.AreEqual(b.Length, written);
            var r = new FullDecimal(b);
            Assert.AreEqual(v.Mantissa, r.Mantissa);
            Assert.AreEqual(v.Scale, r.Scale);
            Assert.AreEqual(v.GetHashCode(), r.GetHashCode());
            // the mantissa as BigInteger writes it
            byte[] m = v.Mantissa.ToByteArray();
            CollectionAssert.AreEqual(m, b.Skip(b.Length - m.Length).ToArray());
        }
        // extra sign bytes are accepted, and a small value comes back compact (equal, same hash)
        var padded = new FullDecimal(FromHex("04" + "96" + new string('0', 60)));
        Assert.AreEqual("1.50", padded.ToString(Inv));
        Assert.AreEqual(D("1.50").GetHashCode(), padded.GetHashCode());
        Assert.AreEqual("-1.50", new FullDecimal(FromHex("04" + "6aff" + new string('f', 40))).ToString(Inv));
        // invalid inputs
        Assert.ThrowsException<ArgumentException>(() => new FullDecimal(Array.Empty<byte>()));
        Assert.ThrowsException<ArgumentException>(() => new FullDecimal(new byte[] { 0x04 }));
        Assert.ThrowsException<ArgumentException>(() => new FullDecimal(new byte[] { 0x80, 0x80 }));
        Assert.ThrowsException<ArgumentException>(() => new FullDecimal(FromHex("ffffffffff0100")));
        Assert.ThrowsException<ArgumentNullException>(() => new FullDecimal((byte[])null!));
        Assert.ThrowsException<OverflowException>(() => new FullDecimal(FromHex("feffffff0f01")));   // scale 2^31 - 1
    }
}
