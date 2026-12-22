using System;

namespace FullNumerics
{
    // Conversions into FullDecimal (design D11): implicit and exact from the integers, FullInt and
    // decimal. Out of FullDecimal (to integers, FullInt, decimal, double) and from double come with
    // stage 6.
    public readonly partial struct FullDecimal
    {
        // every integer type of its own (as decimal and BigInteger): byte alone would be ambiguous
        // between int and uint
        public static implicit operator FullDecimal(sbyte value) => new FullDecimal(value, 0);
        public static implicit operator FullDecimal(byte value) => new FullDecimal(0, value, false, 0);
        public static implicit operator FullDecimal(short value) => new FullDecimal(value, 0);
        public static implicit operator FullDecimal(ushort value) => new FullDecimal(0, value, false, 0);
        public static implicit operator FullDecimal(char value) => new FullDecimal(0, value, false, 0);
        public static implicit operator FullDecimal(int value) => new FullDecimal(value, 0);
        public static implicit operator FullDecimal(uint value) => new FullDecimal(0, value, false, 0);
        public static implicit operator FullDecimal(long value) => new FullDecimal(value, 0);
        public static implicit operator FullDecimal(ulong value) => new FullDecimal(0, value, false, 0);

        /// <summary>The integer, scale 0 (copied). ArgumentNullException for null.</summary>
        public static implicit operator FullDecimal(FullInt value)
        {
            if (value is null) throw new ArgumentNullException(nameof(value));
            return FromMantissa(value, 0, copy: true);
        }

        /// <summary>
        /// The same value and scale (1.50m gives 1.50); decimal's negative zero becomes zero with the
        /// same scale (design A10).
        /// </summary>
        public static implicit operator FullDecimal(decimal value)
        {
#if NET5_0_OR_GREATER
            Span<int> bits = stackalloc int[4];
            decimal.GetBits(value, bits);
#else
            int[] bits = decimal.GetBits(value);
#endif
            ulong lo = (uint)bits[0] | ((ulong)(uint)bits[1] << 32);
            return new FullDecimal((uint)bits[2], lo, bits[3] < 0, (bits[3] >> 16) & 0xFF);
        }
    }
}
