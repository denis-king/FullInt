using System;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace FullNumerics
{
    // Text as BigInteger's (the rules of .NET 10, on every target framework): the standard formats
    // D, G, R, X, B, N, F, C, P, E with the provider's signs and separators; custom formats
    // ("#,##0") through BigInteger itself; Parse / TryParse with every NumberStyles BigInteger takes.
    // The digits come from the engine's fast conversions; this file only arranges them.
    public sealed partial class FullInt
    {
        // .NET 8's NumberStyles.AllowBinarySpecifier (netstandard2.0 has no name for it)
        private const NumberStyles AllowBinarySpecifier = (NumberStyles)0x400;
        private const NumberStyles AnyStyle = (NumberStyles)0x1FF;   // NumberStyles.Any

        // ---- formatting ----

        /// <summary>Decimal, with the current culture's negative sign (as BigInteger).</summary>
        public override string ToString() => FormatDecimal(NumberFormatInfo.CurrentInfo, -1);

        /// <summary>Decimal, with the provider's negative sign.</summary>
        public string ToString(IFormatProvider? provider) => ToString(null, provider);

        /// <inheritdoc cref="ToString(string?, IFormatProvider?)"/>
        public string ToString(string? format) => ToString(format, null);

        /// <summary>
        /// BigInteger's formats. "D" / "G" / "R" (or null, empty): decimal, a number after the letter
        /// is the least count of digits ("G5" as "D5", as BigInteger). "X" / "x", "B": two's
        /// complement, the fewest digits that keep the sign ("0FF" is 255, "F01" is -255; padded with
        /// 0 or F / 1). "N", "F", "C", "P", "E" as for the other integer types. Any other string is a
        /// custom format ("#,##0"), formatted by BigInteger.
        /// </summary>
        public string ToString(string? format, IFormatProvider? provider)
        {
            var nfi = NumberFormatInfo.GetInstance(provider);
            if (string.IsNullOrEmpty(format)) return FormatDecimal(nfi, -1);
            if (!IsStandardFormat(format!, out char kind, out int precision))
                return ((BigInteger)this).ToString(format, nfi);
            switch (kind)
            {
                case 'D': case 'd': case 'G': case 'g': case 'R': case 'r':
                    return FormatDecimal(nfi, precision);
                case 'X': case 'x':
                    return FormatTwosComplement(4, kind == 'x', precision);
                case 'B': case 'b':
                    return FormatTwosComplement(1, false, precision);
                case 'N': case 'n': case 'F': case 'f': case 'C': case 'c': case 'P': case 'p':
                    return FormatFixed((char)(kind & ~0x20), precision, nfi);
                case 'E': case 'e':
                    return FormatScientific(kind, precision, nfi);
                default:
                    throw new FormatException($"Format '{format}' is not supported.");
            }
        }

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

        // a letter and up to 999,999,999 as digits: standard; anything else: custom
        private static bool IsStandardFormat(string format, out char kind, out int precision)
        {
            kind = format[0];
            precision = -1;
            if (!((kind >= 'A' && kind <= 'Z') || (kind >= 'a' && kind <= 'z'))) return false;
            long p = 0;
            for (int i = 1; i < format.Length; i++)
            {
                char c = format[i];
                if (c < '0' || c > '9') return false;
                if (p <= 999_999_999) p = p * 10 + (c - '0');
            }
            if (p > 999_999_999) throw new FormatException("The precision of a format is at most 999,999,999.");
            if (format.Length > 1) precision = (int)p;
            return true;
        }

        // the magnitude's decimal digits ("0" for zero)
        private string MagnitudeDigits()
        {
            string s = _engine.ToString(this, 10);
            return IsNegative ? s.Substring(1) : s;
        }

        private string FormatDecimal(NumberFormatInfo nfi, int precision)
        {
            string s = _engine.ToString(this, 10);   // "-" in front of a negative value
            if (!IsNegative) return precision > s.Length ? s.PadLeft(precision, '0') : s;
            if (precision <= s.Length - 1 && nfi.NegativeSign == "-") return s;
            string digits = s.Substring(1);
            if (precision > digits.Length) digits = digits.PadLeft(precision, '0');
            return nfi.NegativeSign + digits;
        }

        // bits 4: hexadecimal, 1: binary
        private string FormatTwosComplement(int bits, bool lower, int precision)
        {
            int half = 1 << (bits - 1);   // a top digit from here up: negative
            if (!IsNegative)
            {
                string digits = Digits(bits, lower);
                if (!IsZero && DigitValue(digits[0]) >= half) digits = "0" + digits;
                return precision > digits.Length ? digits.PadLeft(precision, '0') : digits;
            }
            var w = TwosComplementWords();   // least significant first, the top bit set
            int perWord = 64 / bits;
            string alphabet = lower ? "0123456789abcdef" : "0123456789ABCDEF";
            var all = new char[w.Length * perWord];
            ulong mask = (1UL << bits) - 1;
            for (int i = 0; i < w.Length; i++)
            {
                ulong v = w[w.Length - 1 - i];
                for (int d = 0; d < perWord; d++)
                    all[i * perWord + d] = alphabet[(int)((v >> ((perWord - 1 - d) * bits)) & mask)];
            }
            char fill = alphabet[(int)mask];   // F or 1: the sign extension
            int start = 0;
            while (start < all.Length - 1 && all[start] == fill && DigitValue(all[start + 1]) >= half) start++;
            int length = all.Length - start;
            if (precision <= length) return new string(all, start, length);
            return new string(fill, precision - length) + new string(all, start, length);
        }

        private static int DigitValue(char c) => c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10;

        // the magnitude in base 2^bits (1: binary, 4: hex), no leading zeros
        private string Digits(int bits, bool lower)
        {
            int top = Top();
            int perWord = 64 / bits;
            var sb = new StringBuilder((_value.Length - top) * perWord);
            string alphabet = lower ? "0123456789abcdef" : "0123456789ABCDEF";
            ulong mask = (1UL << bits) - 1;
            for (int i = top; i < _value.Length; i++)
            {
                ulong w = _value[i];
                for (int d = perWord - 1; d >= 0; d--)
                {
                    int digit = (int)((w >> (d * bits)) & mask);
                    if (sb.Length == 0 && digit == 0 && !(i == _value.Length - 1 && d == 0)) continue;
                    sb.Append(alphabet[digit]);
                }
            }
            return sb.ToString();
        }

        // the patterns of the other integer types: '#' the number, '-' the negative sign,
        // '$' the currency symbol, '%' the percent symbol
        private static readonly string[] PositiveCurrency = { "$#", "#$", "$ #", "# $" };
        private static readonly string[] NegativeCurrency =
        {
            "($#)", "-$#", "$-#", "$#-", "(#$)", "-#$", "#-$", "#$-", "-# $", "-$ #", "# $-", "$ #-", "$ -#",
            "#- $", "($ #)", "(# $)", "$- #",
        };
        private static readonly string[] PositivePercent = { "# %", "#%", "%#", "% #" };
        private static readonly string[] NegativePercent =
        {
            "-# %", "-#%", "-%#", "%-#", "%#-", "#-%", "#%-", "-% #", "# %-", "% #-", "% -#", "#- %",
        };
        private static readonly string[] NegativeNumber = { "(#)", "-#", "- #", "#-", "# -" };

        // N, F, C, P: an integer has only zeros after the decimal separator
        private string FormatFixed(char kind, int precision, NumberFormatInfo nfi)
        {
            string digits = MagnitudeDigits();
            int decimals;
            int[]? sizes = null;
            string group = "", separator;
            switch (kind)
            {
                case 'F':
                    decimals = precision >= 0 ? precision : nfi.NumberDecimalDigits;
                    separator = nfi.NumberDecimalSeparator;
                    break;
                case 'N':
                    decimals = precision >= 0 ? precision : nfi.NumberDecimalDigits;
                    sizes = nfi.NumberGroupSizes; group = nfi.NumberGroupSeparator; separator = nfi.NumberDecimalSeparator;
                    break;
                case 'C':
                    decimals = precision >= 0 ? precision : nfi.CurrencyDecimalDigits;
                    sizes = nfi.CurrencyGroupSizes; group = nfi.CurrencyGroupSeparator; separator = nfi.CurrencyDecimalSeparator;
                    break;
                default:   // P: times 100
                    decimals = precision >= 0 ? precision : nfi.PercentDecimalDigits;
                    sizes = nfi.PercentGroupSizes; group = nfi.PercentGroupSeparator; separator = nfi.PercentDecimalSeparator;
                    if (!IsZero) digits += "00";
                    break;
            }
            var sb = new StringBuilder(digits.Length + digits.Length / 3 * group.Length + decimals + 8);
            AppendGrouped(sb, digits, sizes, group);
            if (decimals > 0) sb.Append(separator).Append('0', decimals);
            string number = sb.ToString();
            string pattern = kind switch
            {
                'F' => IsNegative ? "-#" : "#",
                'N' => IsNegative ? NegativeNumber[nfi.NumberNegativePattern] : "#",
                'C' => IsNegative ? NegativeCurrency[nfi.CurrencyNegativePattern] : PositiveCurrency[nfi.CurrencyPositivePattern],
                _ => IsNegative ? NegativePercent[nfi.PercentNegativePattern] : PositivePercent[nfi.PercentPositivePattern],
            };
            var result = new StringBuilder(number.Length + 8);
            foreach (char c in pattern)
            {
                switch (c)
                {
                    case '#': result.Append(number); break;
                    case '-': result.Append(nfi.NegativeSign); break;
                    case '$': result.Append(nfi.CurrencySymbol); break;
                    case '%': result.Append(nfi.PercentSymbol); break;
                    default: result.Append(c); break;
                }
            }
            return result.ToString();
        }

        // groups from the right: sizes[0], sizes[1], ..., the last size repeated; a size 0 ends them
        private static void AppendGrouped(StringBuilder sb, string digits, int[]? sizes, string separator)
        {
            if (sizes == null || sizes.Length == 0 || separator.Length == 0)
            {
                sb.Append(digits);
                return;
            }
            var cuts = new System.Collections.Generic.List<int>();
            int pos = digits.Length, index = 0, size = sizes[0];
            while (size > 0 && pos - size > 0)
            {
                pos -= size;
                cuts.Add(pos);
                if (index < sizes.Length - 1) size = sizes[++index];
            }
            int from = 0;
            for (int i = cuts.Count - 1; i >= 0; i--)
            {
                sb.Append(digits, from, cuts[i] - from).Append(separator);
                from = cuts[i];
            }
            sb.Append(digits, from, digits.Length - from);
        }

        // E: one digit, the decimal separator, precision digits (rounded half away from zero),
        // then E+ddd (at least three digits)
        private string FormatScientific(char kind, int precision, NumberFormatInfo nfi)
        {
            int p = precision >= 0 ? precision : 6;
            string d = MagnitudeDigits();
            int exponent = d.Length - 1;
            var m = new char[p + 1];
            for (int i = 0; i <= p; i++) m[i] = i < d.Length ? d[i] : '0';
            if (d.Length > p + 1 && d[p + 1] >= '5')
            {
                int i = p;
                while (i >= 0 && m[i] == '9') m[i--] = '0';
                if (i >= 0) m[i]++;
                else
                {
                    m[0] = '1';   // 9.99 to 10.0: one more in the exponent
                    exponent++;
                }
            }
            var sb = new StringBuilder(p + 12);
            if (IsNegative) sb.Append(nfi.NegativeSign);
            sb.Append(m[0]);
            if (p > 0) sb.Append(nfi.NumberDecimalSeparator).Append(m, 1, p);
            sb.Append(kind).Append(nfi.PositiveSign).Append(exponent.ToString("D3", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        // ---- parsing ----

        private enum ParseStatus { OK, Failed, Overflow }

        /// <summary>
        /// NumberStyles.Integer with the current culture, as BigInteger.Parse(string): white space
        /// around, a sign, decimal digits. Hexadecimal: Parse(s, NumberStyles.HexNumber).
        /// </summary>
        public static FullInt Parse(string value) => Parse(NotNull(value).AsSpan(), NumberStyles.Integer, null);
        public static FullInt Parse(string value, NumberStyles style) => Parse(NotNull(value).AsSpan(), style, null);
        public static FullInt Parse(string value, IFormatProvider? provider) => Parse(NotNull(value).AsSpan(), NumberStyles.Integer, provider);
        public static FullInt Parse(string value, NumberStyles style, IFormatProvider? provider) => Parse(NotNull(value).AsSpan(), style, provider);
        public static FullInt Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s, NumberStyles.Integer, provider);

        private static string NotNull(string value) => value ?? throw new ArgumentNullException(nameof(value));

        /// <summary>
        /// BigInteger's number styles: with AllowDecimalPoint / AllowExponent the value must still be
        /// an integer ("1.0", "12e3"; "1.5" is a FormatException); AllowHexSpecifier and
        /// AllowBinarySpecifier read two's complement ("FF" is -1, "0FF" 255).
        /// </summary>
        public static FullInt Parse(ReadOnlySpan<char> value, NumberStyles style = NumberStyles.Integer, IFormatProvider? provider = null)
        {
            ValidateStyle(style);
            switch (ParseCore(value, style, NumberFormatInfo.GetInstance(provider), out var result))
            {
                case ParseStatus.OK: return result;
                case ParseStatus.Overflow: throw new OverflowException("The exponent of the value is too large.");
                default: throw new FormatException("The value could not be parsed as an integer.");
            }
        }

        public static bool TryParse(string? value, out FullInt result) => TryParse(value.AsSpan(), NumberStyles.Integer, null, out result);
        public static bool TryParse(ReadOnlySpan<char> value, out FullInt result) => TryParse(value, NumberStyles.Integer, null, out result);
        public static bool TryParse(string? s, IFormatProvider? provider, out FullInt result) => TryParse(s.AsSpan(), NumberStyles.Integer, provider, out result);
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out FullInt result) => TryParse(s, NumberStyles.Integer, provider, out result);
        public static bool TryParse(string? value, NumberStyles style, IFormatProvider? provider, out FullInt result) => TryParse(value.AsSpan(), style, provider, out result);

        /// <inheritdoc cref="Parse(ReadOnlySpan{char}, NumberStyles, IFormatProvider?)"/>
        public static bool TryParse(ReadOnlySpan<char> value, NumberStyles style, IFormatProvider? provider, out FullInt result)
        {
            ValidateStyle(style);
            if (ParseCore(value, style, NumberFormatInfo.GetInstance(provider), out result) == ParseStatus.OK) return true;
            result = new FullInt();
            return false;
        }

        private static void ValidateStyle(NumberStyles style)
        {
            if ((style & ~(AnyStyle | NumberStyles.AllowHexSpecifier | AllowBinarySpecifier)) != 0)
                throw new ArgumentException("An undefined NumberStyles value is being used.", nameof(style));
            var specifier = style & (NumberStyles.AllowHexSpecifier | AllowBinarySpecifier);
            if (specifier != 0 && (specifier == (NumberStyles.AllowHexSpecifier | AllowBinarySpecifier)
                || (style & ~(NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | specifier)) != 0))
                throw new ArgumentException("With AllowHexSpecifier or AllowBinarySpecifier only the white space styles are allowed.", nameof(style));
        }

        private static ParseStatus ParseCore(ReadOnlySpan<char> s, NumberStyles style, NumberFormatInfo info, out FullInt result)
        {
            if ((style & NumberStyles.AllowHexSpecifier) != 0) return ParseTwosComplement(s, style, 4, out result);
            if ((style & AllowBinarySpecifier) != 0) return ParseTwosComplement(s, style, 1, out result);
            if (style == NumberStyles.Integer && TryParsePlain(s, info, out result)) return ParseStatus.OK;
            return ParseNumber(s, style, info, out result);
        }

        // NumberStyles.Integer's common text - white space, a sign, ASCII digits, white space - straight
        // to the digits' conversion (the general parser walks a state machine with the culture's
        // separators a character: 15-25% of Parse's time); false: anything else, for the general parser
        private static bool TryParsePlain(ReadOnlySpan<char> s, NumberFormatInfo info, out FullInt result)
        {
            result = null!;
            int lo = 0, hi = s.Length;
            while (lo < hi && IsWhite(s[lo])) lo++;
            while (hi > lo && IsWhite(s[hi - 1])) hi--;
            bool negative = false;
            string neg = info.NegativeSign, pos = info.PositiveSign;
            if (neg.Length > 0 && s.Slice(lo, hi - lo).StartsWith(neg.AsSpan(), StringComparison.Ordinal)) { negative = true; lo += neg.Length; }
            else if (pos.Length > 0 && s.Slice(lo, hi - lo).StartsWith(pos.AsSpan(), StringComparison.Ordinal)) lo += pos.Length;
            if (lo >= hi) return false;
            var digits = s.Slice(lo, hi - lo);
            for (int i = 0; i < digits.Length; i++)
                if ((uint)(digits[i] - '0') > 9) return false;
            result = _engine.FromDecimalDigits(digits, negative);
            if (result.IsZero) result = new FullInt(0);   // "-0"
            return true;
        }

        private static bool IsWhite(char c) => c == ' ' || (c >= '\t' && c <= '\r');
        private static bool IsDigit(char c) => c >= '0' && c <= '9';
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
        // the order and the rules of the other integer types
        private static ParseStatus ParseNumber(ReadOnlySpan<char> s, NumberStyles styles, NumberFormatInfo info, out FullInt result)
        {
            const int StateSign = 1, StateParens = 2, StateDigits = 4, StateNonZero = 8, StateDecimal = 16, StateCurrency = 32;
            result = new FullInt();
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

            // the significant digits: from the first non-zero one to the last non-zero one
            int first = -1, last = -1, count = 0, significant = 0;
            long scale = 0;   // the digits before the decimal separator, from the first non-zero one
            bool separated = false;   // a separator between the first and the last digit
            while (true)
            {
                if (IsDigit(ch))
                {
                    state |= StateDigits;
                    if (ch != '0' || (state & StateNonZero) != 0)
                    {
                        if (first < 0) first = p;
                        count++;
                        if (ch != '0')
                        {
                            last = p;
                            significant = count;
                        }
                        if ((state & StateDecimal) == 0) scale++;
                        state |= StateNonZero;
                    }
                    else if ((state & StateDecimal) != 0) scale--;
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
            if ((state & StateDigits) == 0) return ParseStatus.Failed;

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
                    long exponent = 0;
                    do
                    {
                        if (exponent >= 100_000_000)   // too large: OverflowException (or 0 for zero digits)
                        {
                            exponent = int.MaxValue;
                            scale = 0;
                            while (IsDigit(ch)) ch = At(s, ++p);
                            break;
                        }
                        exponent = exponent * 10 + (ch - '0');
                        ch = At(s, ++p);
                    } while (IsDigit(ch));
                    scale += negativeExponent ? -exponent : exponent;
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
            if ((state & StateParens) != 0) return ParseStatus.Failed;
            for (int i = p; i < s.Length; i++)
                if (s[i] != '\0') return ParseStatus.Failed;   // only '\0's may follow

            if ((state & StateNonZero) == 0) return ParseStatus.OK;   // zero (also "-0")
            if (scale == int.MaxValue) return ParseStatus.Overflow;
            if (scale < significant) return ParseStatus.Failed;   // a non-zero fraction

            FullInt value;
            if (!separated) value = _engine.FromDecimalDigits(s.Slice(first, last - first + 1), negative);   // no string made
            else
            {
                var sb = new StringBuilder(significant);
                for (int i = first; i <= last; i++)
                    if (IsDigit(s[i])) sb.Append(s[i]);
                value = _engine.FromDecimalDigits(sb.ToString().AsSpan(), negative);
            }
            long zeros = scale - significant;
            if (zeros > 0) value *= Pow(new FullInt(10), (int)zeros);
            result = value;
            return ParseStatus.OK;
        }

        // hexadecimal (bits 4) or binary (bits 1) digits as two's complement; white space around
        // as the style allows, then only '\0's
        private static ParseStatus ParseTwosComplement(ReadOnlySpan<char> s, NumberStyles style, int bits, out FullInt result)
        {
            result = new FullInt();
            int start = 0, end = s.Length;
            if ((style & NumberStyles.AllowLeadingWhite) != 0)
                while (start < end && IsWhite(s[start])) start++;
            while (end > start && s[end - 1] == '\0') end--;
            if ((style & NumberStyles.AllowTrailingWhite) != 0)
                while (end > start && IsWhite(s[end - 1])) end--;
            var digits = s.Slice(start, end - start);
            if (digits.IsEmpty) return ParseStatus.Failed;
            string hex;
            if (bits == 4)
            {
                foreach (char c in digits)
                    if (!(IsDigit(c) || ((c | 0x20) >= 'a' && (c | 0x20) <= 'f'))) return ParseStatus.Failed;
                hex = digits.ToString();
            }
            else
            {
                foreach (char c in digits)
                    if (c != '0' && c != '1') return ParseStatus.Failed;
                // to hexadecimal digits, four bits each (zeros in front)
                int pad = (4 - digits.Length % 4) % 4;
                var h = new char[(digits.Length + pad) / 4];
                for (int i = 0; i < h.Length; i++)
                {
                    int v = 0;
                    for (int j = 0; j < 4; j++)
                    {
                        int k = i * 4 + j - pad;
                        v = (v << 1) | (k >= 0 && digits[k] == '1' ? 1 : 0);
                    }
                    h[i] = "0123456789ABCDEF"[v];
                }
                hex = new string(h);
            }
            var magnitude = _engine.ToFullInt("0x" + hex);
            if (DigitValue(digits[0]) >= (1 << (bits - 1)))   // the top digit's high bit: the sign
                magnitude -= One << (bits * digits.Length);
            result = magnitude;
            return ParseStatus.OK;
        }
    }
}
