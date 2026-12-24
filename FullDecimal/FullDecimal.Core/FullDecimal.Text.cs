using System;
using System.Globalization;
using System.Text;

namespace FullNumerics
{
    // Text as decimal's, by the rules of .NET 8 and 10 on every target framework (stage 8):
    // ToString() is "G" with the current culture, Parse(string) reads NumberStyles.Number plus an
    // exponent with the current culture. The formats themselves are in FullDecimal.Format.cs.
    //
    // "G" without a precision (and ToString()) has a bounded form (design A8, §6.2): with the
    // adjusted exponent a = digits − 1 − scale (the exponent of the leading digit)
    //   scale ≥ 0 and a ≥ −28: plain, every digit of the mantissa: "1.50", "-0.003", "0.00", "12";
    //              every decimal value prints as decimal prints it (its smallest a is −28)
    //   otherwise: scientific, d.ddd and the exponent a: 1 with scale −3 is "1E+3", 120 with scale
    //              −2 is "1.20E+4", 1 with scale 29 is "1E-29", 0 with scale 40 is "0E-40"
    // The bound on a keeps the text as long as the mantissa plus 30 characters: a plain form of
    // 1E-1073741760 would be a billion zeros. The stable form promised across versions is this one
    // with the invariant culture; Parse with the same culture gives back the value and the scale.
    public readonly partial struct FullDecimal : IFormattable
#if NET8_0_OR_GREATER
        , ISpanFormattable
#endif
    {
        // decimal.Parse(string) takes NumberStyles.Number; the exponent is added so that every text
        // of ToString() parses back (a negative scale prints as "1E+3")
        private const NumberStyles DefaultStyle = NumberStyles.Number | NumberStyles.AllowExponent;
        private const NumberStyles AllowBinarySpecifier = (NumberStyles)0x400;   // .NET 8's name
        private const NumberStyles AnyStyle = (NumberStyles)0x1FF;               // NumberStyles.Any

        // ---- formatting ----

        /// <summary>
        /// "G" with the current culture, as decimal: plain with every digit ("1.50", "-0.003")
        /// while the scale is ≥ 0 and at most 28 zeros follow the point, scientific otherwise
        /// ("1E+3", "1E-29"). <c>ToString(CultureInfo.InvariantCulture)</c> is the stable form.
        /// </summary>
        public override string ToString() => FormatDefault(NumberFormatInfo.CurrentInfo, 'E');

        /// <summary>"G" with the provider's signs and decimal separator.</summary>
        public string ToString(IFormatProvider? provider) => FormatDefault(NumberFormatInfo.GetInstance(provider), 'E');

        /// <inheritdoc cref="ToString(string?, IFormatProvider?)"/>
        public string ToString(string? format) => ToString(format, null);

        /// <summary>
        /// decimal's formats (the rules of .NET 8 and 10). "G" / "R" (or null, empty): every digit,
        /// trailing zeros kept; "Gn": n significant digits, trailing zeros removed, scientific when
        /// the exponent is ≥ n or below −4; "G0": every significant digit. "F", "N", "C", "P": n
        /// decimals (the culture's count by default); "E": n decimals (6 by default) and an exponent
        /// of at least three digits. Rounding is half away from zero, and a value that rounds to zero
        /// has no sign. Any other string is a custom format ("#,##0.00", "0.###E+0", sections with
        /// ';'), for every value, also outside decimal's range. "D", "X" and other letters throw
        /// FormatException, as with decimal.
        /// </summary>
        public string ToString(string? format, IFormatProvider? formatProvider)
        {
            var nfi = NumberFormatInfo.GetInstance(formatProvider);
            if (string.IsNullOrEmpty(format)) return FormatDefault(nfi, 'E');
            return FormatWith(format!, nfi);
        }

        /// <summary>Writes <see cref="ToString(string?, IFormatProvider?)"/> into destination; false when it does not fit.</summary>
        public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format = default, IFormatProvider? provider = null)
        {
            string text = ToString(format.IsEmpty ? null : format.ToString(), provider);
            if (text.Length > destination.Length)
            {
                charsWritten = 0;
                return false;
            }
            text.AsSpan().CopyTo(destination);
            charsWritten = text.Length;
            return true;
        }

        // "G" without a precision: the bounded form above with the culture's signs and separator
        private string FormatDefault(NumberFormatInfo nfi, char exponentChar)
        {
            // the digits of the magnitude: a compact value up to 2^64 in the thread's buffer (no string)
            string? big = null;
            char[] buf;
            int length;
            if (_big is null && _hi == 0)
            {
                buf = t_digits ??= new char[40];
                ulong v = _lo;
                int p = 20;
                do
                {
                    ulong q = v / 10;
                    buf[--p] = (char)('0' + (int)(v - q * 10));
                    v = q;
                } while (v != 0);
                length = 20 - p;
                if (p != 0) Array.Copy(buf, p, buf, 0, length);
            }
            else
            {
                big = MagnitudeDigits();
                buf = Array.Empty<char>();
                length = big.Length;
            }
            int scale = Scale;
            bool negative = IsNegative;
            if (scale == 0 && !negative) return big ?? new string(buf, 0, length);
            var sb = Builder(length + 16L);
            void Digits(int start, int count)
            {
                if (big is not null) sb.Append(big, start, count);
                else sb.Append(buf, start, count);
            }
            if (negative) sb.Append(nfi.NegativeSign);
            long adjusted = length - 1L - scale;
            if (scale >= 0 && adjusted >= -28)
            {
                if (scale == 0) Digits(0, length);
                else if (length > scale)
                {
                    Digits(0, length - scale);
                    sb.Append(nfi.NumberDecimalSeparator);
                    Digits(length - scale, scale);
                }
                else
                {
                    sb.Append('0').Append(nfi.NumberDecimalSeparator).Append('0', scale - length);
                    Digits(0, length);
                }
            }
            else
            {
                Digits(0, 1);
                if (length > 1)
                {
                    sb.Append(nfi.NumberDecimalSeparator);
                    Digits(1, length - 1);
                }
                sb.Append(exponentChar).Append(adjusted < 0 ? nfi.NegativeSign : nfi.PositiveSign)
                  .Append((adjusted < 0 ? -adjusted : adjusted).ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        // the decimal digits of |mantissa| ("0" for zero)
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

        // ---- parsing ----

        /// <summary>
        /// Parses with NumberStyles.Number plus AllowExponent and the current culture: white space,
        /// a sign (leading or trailing), digits with group separators and a decimal separator, an
        /// exponent ("1.5E-3"). The scale is as written: "1.50" has scale 2, "1E+3" scale −3,
        /// "150e-2" is 1.50. FormatException for other text, OverflowException when the scale is
        /// outside ±<see cref="MaxScale"/>.
        /// </summary>
        public static FullDecimal Parse(string s) => Parse(NotNull(s).AsSpan(), DefaultStyle, null);

        /// <summary>Parses with the given styles and the current culture (see <see cref="Parse(ReadOnlySpan{char}, NumberStyles, IFormatProvider?)"/>).</summary>
        public static FullDecimal Parse(string s, NumberStyles style) => Parse(NotNull(s).AsSpan(), style, null);

        /// <summary>Parses with NumberStyles.Number plus AllowExponent and the provider's signs and separators.</summary>
        public static FullDecimal Parse(string s, IFormatProvider? provider) => Parse(NotNull(s).AsSpan(), DefaultStyle, provider);

        /// <inheritdoc cref="Parse(ReadOnlySpan{char}, NumberStyles, IFormatProvider?)"/>
        public static FullDecimal Parse(string s, NumberStyles style, IFormatProvider? provider) => Parse(NotNull(s).AsSpan(), style, provider);

        /// <inheritdoc cref="Parse(string, IFormatProvider?)"/>
        public static FullDecimal Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s, DefaultStyle, provider);

        /// <summary>
        /// decimal's number styles and the provider's signs and separators (the current culture's
        /// when null). The scale is as written ("1.50" has scale 2, "1E+3" scale −3); nothing is
        /// rounded. AllowHexSpecifier and AllowBinarySpecifier throw ArgumentException, as with
        /// decimal. FormatException for text the styles do not allow, OverflowException when the
        /// scale is outside ±<see cref="MaxScale"/>.
        /// </summary>
        public static FullDecimal Parse(ReadOnlySpan<char> s, NumberStyles style = DefaultStyle, IFormatProvider? provider = null)
        {
            ValidateStyle(style);
            switch (ParseNumber(s, style, NumberFormatInfo.GetInstance(provider), out FullDecimal result))
            {
                case ParseStatus.Ok: return result;
                case ParseStatus.Overflow: throw new OverflowException("FullDecimal: the scale is outside ±" + MaxScale + ".");
                default: throw new FormatException("FullDecimal: the text is not a decimal number.");
            }
        }

        /// <summary>Parses as <see cref="Parse(string)"/>; false (and zero) for invalid text or a scale out of range.</summary>
        public static bool TryParse(string? s, out FullDecimal result) => TryParse(s.AsSpan(), DefaultStyle, null, out result);

        /// <inheritdoc cref="TryParse(string, out FullDecimal)"/>
        public static bool TryParse(ReadOnlySpan<char> s, out FullDecimal result) => TryParse(s, DefaultStyle, null, out result);

        /// <summary>Parses as <see cref="Parse(string, IFormatProvider?)"/>; false (and zero) for invalid text or a scale out of range.</summary>
        public static bool TryParse(string? s, IFormatProvider? provider, out FullDecimal result) => TryParse(s.AsSpan(), DefaultStyle, provider, out result);

        /// <inheritdoc cref="TryParse(string, IFormatProvider?, out FullDecimal)"/>
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out FullDecimal result) => TryParse(s, DefaultStyle, provider, out result);

        /// <inheritdoc cref="TryParse(ReadOnlySpan{char}, NumberStyles, IFormatProvider?, out FullDecimal)"/>
        public static bool TryParse(string? s, NumberStyles style, IFormatProvider? provider, out FullDecimal result) => TryParse(s.AsSpan(), style, provider, out result);

        /// <summary>
        /// Parses as <see cref="Parse(ReadOnlySpan{char}, NumberStyles, IFormatProvider?)"/>; false
        /// (and zero) for invalid text or a scale out of range. An invalid style throws, as with decimal.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider? provider, out FullDecimal result)
        {
            ValidateStyle(style);
            if (ParseNumber(s, style, NumberFormatInfo.GetInstance(provider), out result) == ParseStatus.Ok) return true;
            result = default;
            return false;
        }

        private static string NotNull(string s) => s ?? throw new ArgumentNullException(nameof(s));

        private static void ValidateStyle(NumberStyles style)
        {
            if ((style & ~(AnyStyle | NumberStyles.AllowHexSpecifier | AllowBinarySpecifier)) != 0)
                throw new ArgumentException("An undefined NumberStyles value is being used.", nameof(style));
            if ((style & (NumberStyles.AllowHexSpecifier | AllowBinarySpecifier)) != 0)
                throw new ArgumentException("The number styles AllowHexSpecifier and AllowBinarySpecifier are not supported on decimal types.", nameof(style));
        }

        private enum ParseStatus { Ok, Format, Overflow }

        private static bool IsWhite(char c) => c == ' ' || (c >= '\t' && c <= '\r');
        private static bool IsDigit(char c) => (uint)(c - '0') <= 9;
        private static char At(ReadOnlySpan<char> s, int i) => i < s.Length ? s[i] : '\0';

        // the index after value at p, or -1; a no-break space in value also matches a space
        private static int Match(ReadOnlySpan<char> s, int p, string value)
        {
            if (value.Length == 0) return -1;
            for (int k = 0; k < value.Length; k++, p++)
            {
                char c = At(s, p), v = value[k];
                if (c != v && !((v == ' ' || v == ' ') && c == ' ')) return -1;
            }
            return p;
        }

        // a culture whose negative sign is a minus-like character takes '-' too
        private static int MatchNegative(ReadOnlySpan<char> s, int p, NumberFormatInfo info)
        {
            int next = Match(s, p, info.NegativeSign);
            if (next < 0 && p < s.Length && s[p] == '-' && info.NegativeSign.Length == 1)
            {
                switch (info.NegativeSign[0])
                {
                    case '‒': case '⁻': case '₋': case '−': case '➖': case '﹣': case '－':
                        return p + 1;
                }
            }
            return next;
        }

        // white space and signs, digits with separators, an exponent, white space and signs again:
        // the order and the rules of decimal (and of FullInt's parser, which follows the same ones);
        // every digit counts, the trailing zeros too: the scale is as written
        private static ParseStatus ParseNumber(ReadOnlySpan<char> s, NumberStyles styles, NumberFormatInfo info, out FullDecimal result)
        {
            const int StateSign = 1, StateParens = 2, StateDigits = 4, StateNonZero = 8, StateDecimal = 16, StateCurrency = 32;
            result = default;
            string decimalSeparator, groupSeparator;
            string? currency = null;
            bool parsingCurrency = (styles & NumberStyles.AllowCurrencySymbol) != 0;
            if (parsingCurrency)
            {
                currency = info.CurrencySymbol;
                decimalSeparator = info.CurrencyDecimalSeparator;
                groupSeparator = info.CurrencyGroupSeparator;
            }
            else
            {
                decimalSeparator = info.NumberDecimalSeparator;
                groupSeparator = info.NumberGroupSeparator;
            }

            bool negative = false;
            int state = 0, p = 0, next;
            char ch = At(s, p);
            while (true)
            {
                // white space, unless after a sign without a currency symbol ("- 5" only for pattern "- #")
                if (!IsWhite(ch) || (styles & NumberStyles.AllowLeadingWhite) == 0
                    || ((state & StateSign) != 0 && (state & StateCurrency) == 0 && info.NumberNegativePattern != 2))
                {
                    if ((styles & NumberStyles.AllowLeadingSign) != 0 && (state & StateSign) == 0
                        && ((next = Match(s, p, info.PositiveSign)) >= 0 || ((next = MatchNegative(s, p, info)) >= 0 && (negative = true))))
                    {
                        state |= StateSign;
                        p = next - 1;
                    }
                    else if (ch == '(' && (styles & NumberStyles.AllowParentheses) != 0 && (state & StateSign) == 0)
                    {
                        state |= StateSign | StateParens;
                        negative = true;
                    }
                    else if (currency != null && (next = Match(s, p, currency)) >= 0)
                    {
                        state |= StateCurrency;
                        currency = null;
                        p = next - 1;
                    }
                    else break;
                }
                ch = At(s, ++p);
            }

            // the digits from the first non-zero one to the last one, and how many follow the separator
            int first = -1, last = -1, count = 0;
            long fraction = 0;
            bool separated = false;   // a separator after the first non-zero digit
            while (true)
            {
                if (IsDigit(ch))
                {
                    state |= StateDigits;
                    if ((state & StateDecimal) != 0) fraction++;
                    if (ch != '0' || (state & StateNonZero) != 0)
                    {
                        if (first < 0) first = p;
                        last = p;
                        count++;
                        state |= StateNonZero;
                    }
                }
                else if ((styles & NumberStyles.AllowDecimalPoint) != 0 && (state & StateDecimal) == 0
                    && ((next = Match(s, p, decimalSeparator)) >= 0
                        || (parsingCurrency && (state & StateCurrency) == 0 && (next = Match(s, p, info.NumberDecimalSeparator)) >= 0)))
                {
                    state |= StateDecimal;
                    if (first >= 0) separated = true;
                    p = next - 1;
                }
                else if ((styles & NumberStyles.AllowThousands) != 0 && (state & StateDigits) != 0 && (state & StateDecimal) == 0
                    && ((next = Match(s, p, groupSeparator)) >= 0
                        || (parsingCurrency && (state & StateCurrency) == 0 && (next = Match(s, p, info.NumberGroupSeparator)) >= 0)))
                {
                    if (first >= 0) separated = true;
                    p = next - 1;
                }
                else break;
                ch = At(s, ++p);
            }
            if ((state & StateDigits) == 0) return ParseStatus.Format;

            long exponent = 0;
            bool exponentHuge = false;
            if ((ch == 'E' || ch == 'e') && (styles & NumberStyles.AllowExponent) != 0)
            {
                int e = p;
                ch = At(s, ++p);
                bool negativeExponent = false;
                if ((next = Match(s, p, info.PositiveSign)) >= 0) ch = At(s, p = next);
                else if ((next = MatchNegative(s, p, info)) >= 0)
                {
                    ch = At(s, p = next);
                    negativeExponent = true;
                }
                if (IsDigit(ch))
                {
                    do
                    {
                        if (exponent < 1L << 40) exponent = exponent * 10 + (ch - '0');
                        else exponentHuge = true;   // far beyond any scale: only the digits matter now
                        ch = At(s, ++p);
                    } while (IsDigit(ch));
                    if (negativeExponent) exponent = -exponent;
                }
                else ch = At(s, p = e);   // no digits: the 'e' is not part of the number
            }

            while (true)
            {
                if (!IsWhite(ch) || (styles & NumberStyles.AllowTrailingWhite) == 0)
                {
                    if ((styles & NumberStyles.AllowTrailingSign) != 0 && (state & StateSign) == 0
                        && ((next = Match(s, p, info.PositiveSign)) >= 0 || ((next = MatchNegative(s, p, info)) >= 0 && (negative = true))))
                    {
                        p = next - 1;
                        state |= StateSign;
                    }
                    else if (ch == ')' && (state & StateParens) != 0) state &= ~StateParens;
                    else if (currency != null && (next = Match(s, p, currency)) >= 0)
                    {
                        currency = null;
                        p = next - 1;
                    }
                    else break;
                }
                ch = At(s, ++p);
            }
            if ((state & StateParens) != 0) return ParseStatus.Format;
            for (int i = p; i < s.Length; i++)
                if (s[i] != '\0') return ParseStatus.Format;   // only '\0's may follow

            long scale = fraction - exponent;
            if (exponentHuge || scale > MaxScale || scale < -MaxScale) return ParseStatus.Overflow;
            if ((state & StateNonZero) == 0)
            {
                result = new FullDecimal(0, 0, false, (int)scale);   // zero (also "-0"): no sign
                return ParseStatus.Ok;
            }

            if (count <= 19)
            {
                ulong v = 0;
                for (int i = first; i <= last; i++)
                    if (IsDigit(s[i])) v = v * 10 + (ulong)(s[i] - '0');   // 19 digits never wrap a ulong
                result = new FullDecimal(0, v, negative, (int)scale);
                return ParseStatus.Ok;
            }
            ReadOnlySpan<char> digits;
            if (!separated) digits = s.Slice(first, last - first + 1);
            else
            {
                var joined = new char[count];
                int k = 0;
                for (int i = first; i <= last; i++)
                    if (IsDigit(s[i])) joined[k++] = s[i];
                digits = joined;
            }
            FullInt m = FullInt.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
            if (negative) m = -m;
            result = FromMantissa(m, (int)scale, copy: false);
            return ParseStatus.Ok;
        }
    }
}
