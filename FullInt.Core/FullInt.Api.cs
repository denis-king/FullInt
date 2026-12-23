using System;
using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;

namespace FullNumerics
{
    // The members of BigInteger and of generic math that need no .NET 7 type: one surface on every
    // target framework (on .NET 7+ they implement the interfaces too, FullInt.GenericMath.cs).
    // A value handed back "as is" is a copy (sharing the storage until either is written in
    // place): FullInt is mutable through the in-place API, so the argument object itself, handed
    // back, could be changed through the result.
    public sealed partial class FullInt
    {
        // ---- construction (BigInteger's constructors) ----

        /// <summary>Truncated toward zero; OverflowException for NaN and the infinities.</summary>
        public FullInt(double value) : this((FullInt)value) { }

        /// <summary>Truncated toward zero; OverflowException for NaN and the infinities.</summary>
        public FullInt(float value) : this((FullInt)value) { }

        /// <summary>Truncated toward zero.</summary>
        public FullInt(decimal value) : this((FullInt)value) { }

        /// <summary>Two's complement bytes, least significant first, as BigInteger(byte[]).</summary>
        public FullInt(byte[] value) : this(new ReadOnlySpan<byte>(value ?? throw new ArgumentNullException(nameof(value)))) { }

        // ---- classification ----

        /// <summary>True for a positive power of two (as BigInteger.IsPowerOfTwo).</summary>
        public bool IsPowerOfTwo => IsPow2(this);

        public static bool IsEvenInteger(FullInt value) { ThrowIfNull(value, nameof(value)); return value.IsEven; }
        public static bool IsOddInteger(FullInt value) { ThrowIfNull(value, nameof(value)); return !value.IsEven; }
        /// <summary>True for zero too, as BigInteger.IsPositive.</summary>
        public static bool IsPositive(FullInt value) { ThrowIfNull(value, nameof(value)); return !value.IsNegative; }
        // IsNegative(FullInt): FullIntStatics (the instance property holds the name in this type)

        // ---- order, magnitude ----

        /// <summary>value brought into [min, max]; ArgumentException when min &gt; max.</summary>
        public static FullInt Clamp(FullInt value, FullInt min, FullInt max)
        {
            ThrowIfNull(value, nameof(value)); ThrowIfNull(min, nameof(min)); ThrowIfNull(max, nameof(max));
            if (_engine.Compare(min, max) > 0) throw new ArgumentException("min is greater than max.", nameof(min));
            if (_engine.Compare(value, min) < 0) return new FullInt(min);
            if (_engine.Compare(value, max) > 0) return new FullInt(max);
            return new FullInt(value);
        }

        /// <summary>The magnitude of value with the sign of sign (zero counts as positive).</summary>
        public static FullInt CopySign(FullInt value, FullInt sign)
        {
            ThrowIfNull(value, nameof(value)); ThrowIfNull(sign, nameof(sign));
            var result = new FullInt(value);
            result._negative = sign.IsNegative;   // a zero magnitude reads as non-negative anyway
            return result;
        }

        /// <summary>The one with the larger magnitude; equal magnitudes: the positive one.</summary>
        public static FullInt MaxMagnitude(FullInt x, FullInt y) { ThrowIfNull(x, nameof(x)); ThrowIfNull(y, nameof(y)); return new FullInt(CompareMagnitude(x, y) >= 0 ? x : y); }

        /// <summary>The one with the smaller magnitude; equal magnitudes: the negative one.</summary>
        public static FullInt MinMagnitude(FullInt x, FullInt y) { ThrowIfNull(x, nameof(x)); ThrowIfNull(y, nameof(y)); return new FullInt(CompareMagnitude(x, y) <= 0 ? x : y); }

        // |x| vs |y|; equal magnitudes: the positive one is the larger (as Math.MaxMagnitude)
        private static int CompareMagnitude(FullInt x, FullInt y)
        {
            int c = _engine.Compare(Abs(x), Abs(y));
            if (c != 0) return c;
            return x.IsNegative == y.IsNegative ? 0 : x.IsNegative ? -1 : 1;
        }

        // ---- against long / ulong without a FullInt for them ----

        // this vs (otherNegative ? -otherMagnitude : otherMagnitude)
        private int CompareWord(bool otherNegative, ulong otherMagnitude)
        {
            bool negative = IsNegative;
            if (negative != otherNegative) return negative ? -1 : 1;
            int c = Top() < _value.Length - 1 ? 1 : _value[_value.Length - 1].CompareTo(otherMagnitude);
            return negative ? -c : c;
        }

        public int CompareTo(long other) => other < 0 ? CompareWord(true, (ulong)(-(other + 1)) + 1) : CompareWord(false, (ulong)other);
        public int CompareTo(ulong other) => CompareWord(false, other);
        public bool Equals(long other) => CompareTo(other) == 0;
        public bool Equals(ulong other) => CompareTo(other) == 0;

        public static bool operator ==(FullInt? left, long right) => left is not null && left.CompareTo(right) == 0;
        public static bool operator !=(FullInt? left, long right) => !(left == right);
        public static bool operator ==(long left, FullInt? right) => right == left;
        public static bool operator !=(long left, FullInt? right) => !(right == left);
        public static bool operator ==(FullInt? left, ulong right) => left is not null && left.CompareTo(right) == 0;
        public static bool operator !=(FullInt? left, ulong right) => !(left == right);
        public static bool operator ==(ulong left, FullInt? right) => right == left;
        public static bool operator !=(ulong left, FullInt? right) => !(right == left);

        public static bool operator <(FullInt left, long right) { ThrowIfNull(left, nameof(left)); return left.CompareTo(right) < 0; }
        public static bool operator <=(FullInt left, long right) { ThrowIfNull(left, nameof(left)); return left.CompareTo(right) <= 0; }
        public static bool operator >(FullInt left, long right) { ThrowIfNull(left, nameof(left)); return left.CompareTo(right) > 0; }
        public static bool operator >=(FullInt left, long right) { ThrowIfNull(left, nameof(left)); return left.CompareTo(right) >= 0; }
        public static bool operator <(long left, FullInt right) { ThrowIfNull(right, nameof(right)); return right.CompareTo(left) > 0; }
        public static bool operator <=(long left, FullInt right) { ThrowIfNull(right, nameof(right)); return right.CompareTo(left) >= 0; }
        public static bool operator >(long left, FullInt right) { ThrowIfNull(right, nameof(right)); return right.CompareTo(left) < 0; }
        public static bool operator >=(long left, FullInt right) { ThrowIfNull(right, nameof(right)); return right.CompareTo(left) <= 0; }
        public static bool operator <(FullInt left, ulong right) { ThrowIfNull(left, nameof(left)); return left.CompareTo(right) < 0; }
        public static bool operator <=(FullInt left, ulong right) { ThrowIfNull(left, nameof(left)); return left.CompareTo(right) <= 0; }
        public static bool operator >(FullInt left, ulong right) { ThrowIfNull(left, nameof(left)); return left.CompareTo(right) > 0; }
        public static bool operator >=(FullInt left, ulong right) { ThrowIfNull(left, nameof(left)); return left.CompareTo(right) >= 0; }
        public static bool operator <(ulong left, FullInt right) { ThrowIfNull(right, nameof(right)); return right.CompareTo(left) > 0; }
        public static bool operator <=(ulong left, FullInt right) { ThrowIfNull(right, nameof(right)); return right.CompareTo(left) >= 0; }
        public static bool operator >(ulong left, FullInt right) { ThrowIfNull(right, nameof(right)); return right.CompareTo(left) < 0; }
        public static bool operator >=(ulong left, FullInt right) { ThrowIfNull(right, nameof(right)); return right.CompareTo(left) <= 0; }

        // ---- arithmetic returning the result (BigInteger's; the in-place forms take a result first) ----

        public static FullInt Add(FullInt left, FullInt right) { ThrowIfNull(left, nameof(left)); ThrowIfNull(right, nameof(right)); return left + right; }
        public static FullInt Subtract(FullInt left, FullInt right) { ThrowIfNull(left, nameof(left)); ThrowIfNull(right, nameof(right)); return left - right; }
        public static FullInt Multiply(FullInt left, FullInt right) { ThrowIfNull(left, nameof(left)); ThrowIfNull(right, nameof(right)); return left * right; }
        /// <summary>Truncated toward zero; DivideByZeroException for 0.</summary>
        public static FullInt Divide(FullInt dividend, FullInt divisor) { ThrowIfNull(dividend, nameof(dividend)); ThrowIfNull(divisor, nameof(divisor)); return dividend / divisor; }
        /// <summary>The sign of the dividend; DivideByZeroException for 0.</summary>
        public static FullInt Remainder(FullInt dividend, FullInt divisor) { ThrowIfNull(dividend, nameof(dividend)); ThrowIfNull(divisor, nameof(divisor)); return dividend % divisor; }

        /// <summary>The truncated quotient and the remainder (the sign of the dividend).</summary>
        public static (FullInt Quotient, FullInt Remainder) DivRem(FullInt left, FullInt right)
        {
            ThrowIfNull(left, nameof(left)); ThrowIfNull(right, nameof(right));
            var q = DivRem(left, right, out var r);
            return (q, r);
        }

        // ---- logarithms (double, as BigInteger: approximate) ----

        /// <summary>The natural logarithm as a double; NaN for a negative value, -infinity for 0.</summary>
        public static double Log(FullInt value) { ThrowIfNull(value, nameof(value)); return Log(value, Math.E); }

        /// <summary>The base-10 logarithm as a double; NaN for a negative value, -infinity for 0.</summary>
        public static double Log10(FullInt value) { ThrowIfNull(value, nameof(value)); return Log(value, 10); }

        private static readonly double Ln2 = Math.Log(2.0);

        /// <summary>The logarithm in baseValue as a double, with BigInteger's special cases.</summary>
        public static double Log(FullInt value, double baseValue)
        {
            ThrowIfNull(value, nameof(value));
            if (value.IsNegative || baseValue == 1.0) return double.NaN;
            if (double.IsPositiveInfinity(baseValue)) return value.IsOne ? 0.0 : double.NaN;
            if (baseValue == 0.0 && !value.IsOne) return double.NaN;
            long top = value.MagnitudeTop63Sticky(out long scale);   // value ~ top · 2^scale
            if (top == 0) return Math.Log(0.0, baseValue);
            // log2 first, as e + log2(m) with m = top / 2^e in [1, 2]: exact for a power of two, so
            // Log(2^63, 2) is 63, not 63.00000000000001
            int e = 63 - FullHelper.LeadingZeroCount((ulong)top);
            double m = top / (double)(1UL << e);
            double log2 = scale + e + Math.Log(m) / Ln2;
            return log2 / (Math.Log(baseValue) / Ln2);
        }

        // ---- bits ----

        /// <summary>
        /// Bit <paramref name="index"/> of the value in two's complement (as the bitwise operators and
        /// GMP's mpz_tstbit): a negative value has infinitely many ones above its highest bit.
        /// ArgumentOutOfRangeException for a negative index.
        /// </summary>
        public static bool TestBit(FullInt value, long index)
        {
            ThrowIfNull(value, nameof(value));
            if (index < 0) throw new ArgumentOutOfRangeException(nameof(index), "The bit index must be non-negative.");
            var w = value._value;   // most significant first
            long words = index >> 6;
            bool magnitude = words < w.Length && ((w[w.Length - 1 - words] >> (int)(index & 63)) & 1) != 0;
            if (!value.IsNegative) return magnitude;
            // -m = ~(m - 1): below m's lowest set bit zeros, at it a one, above it m's bits inverted
            long lowest = 0;
            for (int i = w.Length - 1; i >= 0; i--, lowest += 64)
                if (w[i] != 0) { lowest += FullHelper.TrailingZeroCount(w[i]); break; }
            return index < lowest ? false : index == lowest || !magnitude;
        }

        /// <summary>The value with bit <paramref name="index"/> set to 1 (two's complement, as TestBit).</summary>
        public static FullInt SetBit(FullInt value, long index) => WithBit(value, index, 1);

        /// <summary>The value with bit <paramref name="index"/> set to 0 (two's complement, as TestBit).</summary>
        public static FullInt ClearBit(FullInt value, long index) => WithBit(value, index, 0);

        /// <summary>The value with bit <paramref name="index"/> inverted (two's complement, as TestBit).</summary>
        public static FullInt FlipBit(FullInt value, long index) => WithBit(value, index, 2);

        // to 0, 1 or inverted (2): a copy when the bit already is as asked; else ±2^index added
        private static FullInt WithBit(FullInt value, long index, int to)
        {
            bool bit = TestBit(value, index);   // checks value and index
            if ((to == 1 && bit) || (to == 0 && !bit)) return new FullInt(value);
            if (index >= int.MaxValue) throw new OverflowException("The result has more than int.MaxValue bits.");
            // two's complement: setting a bit adds 2^index, clearing it subtracts 2^index (for a
            // negative value too: its two's complement digits are those of value mod 2^k)
            var p = One << (int)index;
            return bit ? value - p : value + p;
        }

        /// <summary>True for a positive power of two.</summary>
        public static bool IsPow2(FullInt value)
        {
            ThrowIfNull(value, nameof(value));
            if (value.IsNegative || value.IsZero) return false;
            int top = value.Top();
            if (FullHelper.PopCount(value._value[top]) != 1) return false;
            for (int i = top + 1; i < value._value.Length; i++)
                if (value._value[i] != 0) return false;
            return true;
        }

        /// <summary>floor(log2(value)); ArgumentOutOfRangeException for a negative value, 0 for 0.</summary>
        public static FullInt Log2(FullInt value)
        {
            ThrowIfNull(value, nameof(value));
            if (value.IsNegative) throw new ArgumentOutOfRangeException(nameof(value), "Log2 of a negative value.");
            long bits = value.MagnitudeBitLength();
            return bits == 0 ? Zero : new FullInt(bits - 1);
        }

        // the shortest two's complement form, least significant word first: the magnitude for a
        // non-negative value; for a negative one 2^(64n) - m over the fewest words with the top bit set
        private ulong[] TwosComplementWords()
        {
            var lsf = ToWords(WordOrder.LeastSignificantFirst);
            if (!IsNegative)
            {
                if ((lsf[lsf.Length - 1] >> 63) == 0) return lsf;
                Array.Resize(ref lsf, lsf.Length + 1);   // a zero word keeps it non-negative
                return lsf;
            }
            ulong carry = 1;
            for (int i = 0; i < lsf.Length; i++)
            {
                ulong v = ~lsf[i] + carry;
                carry = carry == 1 && v == 0 ? 1UL : 0UL;
                lsf[i] = v;
            }
            if ((lsf[lsf.Length - 1] >> 63) == 0)
            {
                Array.Resize(ref lsf, lsf.Length + 1);
                lsf[lsf.Length - 1] = ulong.MaxValue;   // the sign extension
            }
            return lsf;
        }

        // words least significant first as little-endian bytes (spare bytes at the end stay zero)
        private static byte[] LittleEndianBytes(ulong[] words, int extraBytes)
        {
            var bytes = new byte[words.Length * 8 + extraBytes];
            for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(i * 8), words[i]);
            return bytes;
        }

        /// <summary>The number of set bits; of the shortest two's complement form (64-bit words) when negative.</summary>
        public static FullInt PopCount(FullInt value)
        {
            ThrowIfNull(value, nameof(value));
            long count = 0;
            foreach (var w in value.IsNegative ? value.TwosComplementWords() : value._value) count += FullHelper.PopCount(w);
            return new FullInt(count);
        }

        /// <summary>The zero bits below the lowest set bit (the same for -x); 64 for 0.</summary>
        public static FullInt TrailingZeroCount(FullInt value)
        {
            ThrowIfNull(value, nameof(value));
            var w = value._value;
            long count = 0;
            for (int i = w.Length - 1; i >= 0; i--)
            {
                if (w[i] != 0) return new FullInt(count + FullHelper.TrailingZeroCount(w[i]));
                count += 64;
            }
            return new FullInt(64);
        }

        /// <summary>The zero bits above the highest set bit in its 64-bit word; 0 for a negative value, 64 for 0.</summary>
        public static FullInt LeadingZeroCount(FullInt value)
        {
            ThrowIfNull(value, nameof(value));
            if (value.IsNegative) return Zero;
            return new FullInt(FullHelper.LeadingZeroCount(value._value[value.Top()]));
        }

        /// <summary>A rotation of the shortest two's complement form in 64-bit words, read back as signed.</summary>
        public static FullInt RotateLeft(FullInt value, int rotateAmount) { ThrowIfNull(value, nameof(value)); return Rotate(value, rotateAmount); }
        /// <summary>A rotation of the shortest two's complement form in 64-bit words, read back as signed.</summary>
        public static FullInt RotateRight(FullInt value, int rotateAmount) { ThrowIfNull(value, nameof(value)); return Rotate(value, -(long)rotateAmount); }   // long: -int.MinValue

        private static FullInt Rotate(FullInt value, long rotateAmount)
        {
            var w = value.TwosComplementWords();
            int bits = w.Length * 64;
            int amount = (int)(rotateAmount % bits);
            if (amount < 0) amount += bits;
            if (amount == 0) return new FullInt(value);
            var r = new ulong[w.Length];
            for (int i = 0; i < bits; i++)
            {
                ulong bit = (w[i >> 6] >> (i & 63)) & 1;
                int j = (i + amount) % bits;
                r[j >> 6] |= bit << (j & 63);
            }
            return new FullInt(LittleEndianBytes(r, 0));
        }

        /// <summary>A logical shift of the shortest two's complement form (64-bit words); &gt;&gt; for a non-negative value.</summary>
        public static FullInt operator >>>(FullInt value, int shiftAmount)
        {
            ThrowIfNull(value, nameof(value));
            if (!value.IsNegative || shiftAmount <= 0) return value >> shiftAmount;
            // a zero byte on top: read back as unsigned
            return new FullInt(LittleEndianBytes(value.TwosComplementWords(), 1), isUnsigned: true) >> shiftAmount;
        }

        // ---- conversions (BigInteger's) ----

        public static implicit operator FullInt(char value) => new FullInt((int)value);
        public static implicit operator FullInt(nint value) => new FullInt((long)value);
        public static implicit operator FullInt(nuint value) => new FullInt((ulong)value);

        /// <summary>The real part, truncated; OverflowException for a non-zero imaginary part.</summary>
        public static explicit operator FullInt(Complex value)
        {
            if (value.Imaginary != 0) throw new OverflowException("A complex value with an imaginary part has no integer value.");
            return (FullInt)value.Real;
        }

        // OverflowException outside [min, max]
        private long InRange(long min, long max, string type)
        {
            if (CompareTo(min) < 0 || CompareTo(max) > 0) throw new OverflowException($"The value does not fit in a {type}.");
            return (long)this;
        }

        public static explicit operator byte(FullInt value) { ThrowIfNull(value, nameof(value)); return (byte)value.InRange(byte.MinValue, byte.MaxValue, "byte"); }
        public static explicit operator sbyte(FullInt value) { ThrowIfNull(value, nameof(value)); return (sbyte)value.InRange(sbyte.MinValue, sbyte.MaxValue, "sbyte"); }
        public static explicit operator short(FullInt value) { ThrowIfNull(value, nameof(value)); return (short)value.InRange(short.MinValue, short.MaxValue, "short"); }
        public static explicit operator ushort(FullInt value) { ThrowIfNull(value, nameof(value)); return (ushort)value.InRange(ushort.MinValue, ushort.MaxValue, "ushort"); }
        public static explicit operator char(FullInt value) { ThrowIfNull(value, nameof(value)); return (char)value.InRange(char.MinValue, char.MaxValue, "char"); }

        public static explicit operator nint(FullInt value)
        {
            ThrowIfNull(value, nameof(value));
            return IntPtr.Size == 8 ? (nint)(long)value : (nint)value.InRange(int.MinValue, int.MaxValue, "nint");
        }

        public static explicit operator nuint(FullInt value)
        {
            ThrowIfNull(value, nameof(value));
            if (IntPtr.Size == 8) return (nuint)(ulong)value;
            if (value.IsNegative || value.CompareTo(uint.MaxValue) > 0) throw new OverflowException("The value does not fit in a nuint.");
            return (nuint)(ulong)value;
        }

        // ---- bytes (BigInteger's) ----

        /// <summary>Two's complement bytes, least significant first, the fewest (as BigInteger.ToByteArray()).</summary>
        public byte[] ToByteArray() => ToByteArray(false, false);

        // text (ToString, Parse, TryParse, TryFormat): FullInt.Text.cs
    }

    /// <summary>
    /// BigInteger's static IsNegative(value) for FullInt (C# 14 and later: FullInt.IsNegative(x));
    /// the name is the instance property IsNegative inside the type, so the static lives here.
    /// </summary>
    public static class FullIntStatics
    {
        extension(FullInt)
        {
            /// <summary>True when value is below zero, as BigInteger.IsNegative(value).</summary>
            public static bool IsNegative(FullInt value) => value.IsNegative;
        }
    }
}
