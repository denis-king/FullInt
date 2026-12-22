using System;
using System.Globalization;
using System.Text;

namespace FullNumerics
{
    // The invariant text form (design A8, §6.2): stable across versions, Parse(ToString(x)) keeps
    // the value and the scale. With the adjusted exponent a = digits − 1 − scale (the exponent of
    // the leading digit):
    //   scale ≥ 0 and a ≥ −28: plain, every digit of the mantissa: "1.50", "-0.003", "0.00", "12";
    //              every decimal value prints as decimal prints it (its smallest a is −28)
    //   otherwise: scientific, d.ddd and the exponent a: 1 with scale −3 is "1E+3", 120 with scale
    //              −2 is "1.20E+4", 1 with scale 29 is "1E-29", 0 with scale 40 is "0E-40"
    // The bound on a keeps the text as long as the mantissa plus 30 characters: a plain form of
    // 1E-1073741760 would be a billion zeros.
    // Formats, NumberStyles and cultures (decimal's) come with stage 8.
    public readonly partial struct FullDecimal
    {
        /// <summary>
        /// The invariant text form: plain for scale ≥ 0 down to 28 zeros after the point ("1.50",
        /// "0.0001"), scientific otherwise ("1E+3", "1E-29"); Parse gives back the same value and scale.
        /// </summary>
        public override string ToString()
        {
            string digits = MagnitudeDigits();
            int scale = Scale;
            bool negative = IsNegative;
            if (scale == 0) return negative ? "-" + digits : digits;
            var sb = new StringBuilder(digits.Length + 16);
            if (negative) sb.Append('-');
            long adjusted = digits.Length - 1L - scale;
            if (scale > 0 && adjusted >= -28)
            {
                if (digits.Length > scale)
                {
                    sb.Append(digits, 0, digits.Length - scale).Append('.').Append(digits, digits.Length - scale, scale);
                }
                else
                {
                    sb.Append("0.").Append('0', scale - digits.Length).Append(digits);
                }
            }
            else
            {
                sb.Append(digits[0]);
                if (digits.Length > 1) sb.Append('.').Append(digits, 1, digits.Length - 1);
                sb.Append(adjusted < 0 ? "E-" : "E+").Append((adjusted < 0 ? -adjusted : adjusted).ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        // the decimal digits of |mantissa|
        private string MagnitudeDigits()
        {
            if (_big is not null)
            {
                string s = _big.ToString(CultureInfo.InvariantCulture);
                return s[0] == '-' ? s.Substring(1) : s;
            }
            if (_hi == 0) return _lo.ToString(CultureInfo.InvariantCulture);
            ulong hi = _hi, lo = _lo;
            ulong low19 = Compact96.DivBy64(ref hi, ref lo, Compact96.Pow10[19]);   // the rest < 2^33
            return lo.ToString(CultureInfo.InvariantCulture) + low19.ToString("D19", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Parses the invariant form: optional white space, an optional sign, digits with an optional
        /// point (at least one digit), an optional exponent (e or E, an optional sign, digits). The
        /// scale is the digits after the point minus the exponent: "1.50" has scale 2, "1E+3" scale
        /// −3, "150e-2" is 1.50. FormatException for other text, OverflowException when the scale is
        /// outside ±<see cref="MaxScale"/>.
        /// </summary>
        public static FullDecimal Parse(string s)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            return Parse(s.AsSpan());
        }

        /// <inheritdoc cref="Parse(string)"/>
        public static FullDecimal Parse(ReadOnlySpan<char> s)
        {
            switch (TryParseCore(s, out FullDecimal result))
            {
                case ParseStatus.Ok: return result;
                case ParseStatus.Overflow: throw new OverflowException("FullDecimal: the scale is outside ±" + MaxScale + ".");
                default: throw new FormatException("FullDecimal: the text is not a decimal number.");
            }
        }

        /// <summary>Parses as <see cref="Parse(string)"/>; false (and zero) for invalid text or a scale out of range.</summary>
        public static bool TryParse(string? s, out FullDecimal result) => TryParse(s.AsSpan(), out result);

        /// <inheritdoc cref="TryParse(string, out FullDecimal)"/>
        public static bool TryParse(ReadOnlySpan<char> s, out FullDecimal result)
        {
            if (TryParseCore(s, out result) == ParseStatus.Ok) return true;
            result = default;
            return false;
        }

        private enum ParseStatus { Ok, Format, Overflow }

        private static ParseStatus TryParseCore(ReadOnlySpan<char> s, out FullDecimal result)
        {
            result = default;
            int i = 0, n = s.Length;
            while (i < n && char.IsWhiteSpace(s[i])) i++;
            while (n > i && char.IsWhiteSpace(s[n - 1])) n--;
            bool negative = false;
            if (i < n && (s[i] == '+' || s[i] == '-')) { negative = s[i] == '-'; i++; }

            int intStart = i;
            while (i < n && IsDigit(s[i])) i++;
            int intEnd = i, fracStart = i, fracEnd = i;
            if (i < n && s[i] == '.')
            {
                fracStart = ++i;
                while (i < n && IsDigit(s[i])) i++;
                fracEnd = i;
            }
            int intLen = intEnd - intStart, fracLen = fracEnd - fracStart;
            if (intLen + fracLen == 0) return ParseStatus.Format;

            long exponent = 0;
            bool exponentHuge = false;
            if (i < n && (s[i] == 'e' || s[i] == 'E'))
            {
                i++;
                bool expNegative = false;
                if (i < n && (s[i] == '+' || s[i] == '-')) { expNegative = s[i] == '-'; i++; }
                int expStart = i;
                while (i < n && IsDigit(s[i]))
                {
                    if (exponent < 1L << 40) exponent = exponent * 10 + (s[i] - '0');
                    else exponentHuge = true;   // far beyond any scale: only the digits matter now
                    i++;
                }
                if (i == expStart) return ParseStatus.Format;
                if (expNegative) exponent = -exponent;
            }
            if (i != n) return ParseStatus.Format;

            long scale = fracLen - exponent;
            if (exponentHuge || scale > MaxScale || scale < -MaxScale) return ParseStatus.Overflow;

            // the digits without the point
            ReadOnlySpan<char> digits;
            if (fracLen == 0) digits = s.Slice(intStart, intLen);
            else if (intLen == 0) digits = s.Slice(fracStart, fracLen);
            else
            {
                var joined = new char[intLen + fracLen];
                s.Slice(intStart, intLen).CopyTo(joined);
                s.Slice(fracStart, fracLen).CopyTo(joined.AsSpan(intLen));
                digits = joined;
            }

            int lead = 0;
            while (lead < digits.Length - 1 && digits[lead] == '0') lead++;
            digits = digits.Slice(lead);
            if (digits.Length <= 19)
            {
                ulong v = 0;
                foreach (char c in digits) v = v * 10 + (ulong)(c - '0');
                result = new FullDecimal(0, v, negative, (int)scale);   // 19 digits never wrap a ulong
                return ParseStatus.Ok;
            }
            FullInt m = FullInt.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
            if (negative) m = -m;
            result = FromMantissa(m, (int)scale, copy: false);
            return ParseStatus.Ok;
        }

        private static bool IsDigit(char c) => (uint)(c - '0') <= 9;
    }
}
