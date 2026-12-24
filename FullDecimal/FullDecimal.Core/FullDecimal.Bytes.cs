using System;

namespace FullNumerics
{
    // The binary form (design Q17, a stable format, the same in C++):
    //   the scale as a zigzag LEB128 varint (1..5 bytes: (scale << 1) ^ (scale >> 31), 7 bits a byte,
    //   least significant first, the high bit set on every byte but the last), then the mantissa in
    //   two's complement, least significant byte first, the fewest bytes (BigInteger.ToByteArray()):
    //   1.50 is 04 96 00, -1E+3 is 05 FF, 0.00 is 04 00.
    // The mantissa's length is what remains of the input, so a reader needs the whole encoding: in a
    // stream write GetByteCount() before the bytes.
    public readonly partial struct FullDecimal
    {
        /// <summary>The number of bytes <see cref="ToByteArray"/> returns.</summary>
        public int GetByteCount()
        {
            int head = VarintLength(ZigZag(Scale));
            if (_big is not null) return head + _big.GetByteCount();
            return head + CompactByteCount(_hi, _lo, (_ss & 1) != 0);
        }

        /// <summary>
        /// The binary form: the scale as a zigzag varint, then the mantissa as BigInteger.ToByteArray()
        /// gives it (two's complement, least significant first, the fewest bytes). Read back with
        /// <see cref="FullDecimal(ReadOnlySpan{byte})"/>; value and scale survive.
        /// </summary>
        public byte[] ToByteArray()
        {
            var result = new byte[GetByteCount()];
            TryWriteBytes(result, out _);
            return result;
        }

        /// <summary>Writes the binary form of <see cref="ToByteArray"/>; false (nothing written) when the destination is too short.</summary>
        public bool TryWriteBytes(Span<byte> destination, out int bytesWritten)
        {
            int count = GetByteCount();
            if (destination.Length < count)
            {
                bytesWritten = 0;
                return false;
            }
            uint z = ZigZag(Scale);
            int k = 0;
            while (z >= 0x80)
            {
                destination[k++] = (byte)(z | 0x80);
                z >>= 7;
            }
            destination[k++] = (byte)z;
            if (_big is not null)
            {
                _big.TryWriteBytes(destination.Slice(k), out int n);
                k += n;
            }
            else
            {
                // the two's complement of the signed value in 128 bits, its low bytes
                ulong lo = _lo, hi = _hi;
                if ((_ss & 1) != 0)
                {
                    lo = ~lo + 1;
                    hi = ~hi + (lo == 0 ? 1UL : 0UL);
                }
                int n = count - k;
                for (int i = 0; i < n; i++)
                    destination[k + i] = (byte)(i < 8 ? lo >> (8 * i) : hi >> (8 * (i - 8)));
                k += n;
            }
            bytesWritten = k;
            return true;
        }

        /// <summary>
        /// Reads the binary form of <see cref="ToByteArray"/>. ArgumentException for an input that is
        /// not one (empty, a broken varint, no mantissa byte), OverflowException for a scale outside
        /// ±<see cref="MaxScale"/>. A mantissa with more bytes than needed is accepted.
        /// </summary>
        public FullDecimal(ReadOnlySpan<byte> value)
        {
            int k = 0;
            ulong z = 0;
            for (int shift = 0; ; shift += 7)
            {
                if (k == value.Length || shift > 28) throw BadBytes();
                byte b = value[k++];
                z |= (ulong)(b & 0x7F) << shift;
                if (b < 0x80) break;
            }
            if (z > uint.MaxValue || k == value.Length) throw BadBytes();
            long scale = (long)(z >> 1) ^ -(long)(z & 1);
            int s = CheckScale(scale);
            var m = value.Slice(k);
            if (m.Length <= 16)
            {
                // sign-extended into 128 bits
                bool negative = (m[m.Length - 1] & 0x80) != 0;
                ulong lo = negative ? ulong.MaxValue : 0, hi = lo;
                for (int i = 0; i < m.Length; i++)
                {
                    if (i < 8) lo = (lo & ~(0xFFUL << (8 * i))) | ((ulong)m[i] << (8 * i));
                    else hi = (hi & ~(0xFFUL << (8 * (i - 8)))) | ((ulong)m[i] << (8 * (i - 8)));
                }
                if (negative)
                {
                    lo = ~lo + 1;
                    hi = ~hi + (lo == 0 ? 1UL : 0UL);
                }
                if (hi <= Compact96.U32)
                {
                    this = new FullDecimal(hi, lo, negative, s);
                    return;
                }
            }
            this = FromMantissa(new FullInt(m), s, copy: false);
        }

        /// <summary>Reads the binary form of <see cref="ToByteArray"/> (see <see cref="FullDecimal(ReadOnlySpan{byte})"/>).</summary>
        public FullDecimal(byte[] value)
            : this(new ReadOnlySpan<byte>(value ?? throw new ArgumentNullException(nameof(value))))
        {
        }

        private static uint ZigZag(int scale) => (uint)((scale << 1) ^ (scale >> 31));

        private static int VarintLength(uint z)
        {
            int n = 1;
            while (z >= 0x80)
            {
                z >>= 7;
                n++;
            }
            return n;
        }

        // the fewest two's complement bytes of ±(hi·2^64 + lo): the bit length of m (or of m − 1 for
        // a negative value), plus a sign bit, in bytes
        private static int CompactByteCount(ulong hi, ulong lo, bool negative)
        {
            if (negative)
            {
                hi -= lo == 0 ? 1UL : 0UL;
                lo -= 1;
            }
            int bits = hi != 0 ? 128 - FullHelper.LeadingZeroCount(hi) : lo != 0 ? 64 - FullHelper.LeadingZeroCount(lo) : 0;
            return bits / 8 + 1;
        }

        private static ArgumentException BadBytes() =>
            new ArgumentException("The bytes are not a FullDecimal (a zigzag varint scale, then at least one mantissa byte).", "value");
    }
}
