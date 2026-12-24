using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FullNumerics
{
    // decimal's standard and custom formats, by the rules of .NET 8 and 10, for every value (also
    // outside decimal's range). The value goes into a digit buffer like .NET's number buffer: the
    // digits of the mantissa (trailing zeros kept, none for zero) and the position of the decimal
    // point counted from the first digit (value = 0.d1d2d3… × 10^Position). Rounding cuts the
    // buffer half away from zero, as decimal's formatting does, and drops the sign of a result
    // that became zero.
    public readonly partial struct FullDecimal
    {
        private struct DigitBuffer
        {
            public char[] Digits;
            public int Count;        // the digits in use; 0 for zero
            public long Position;    // the decimal point after this many digits (may be ≤ 0 or > Count)
            public bool Negative;
        }

        // the digits of a compact value up to 2^64 (a thread's buffer: formatting runs no user code,
        // so one call at a time per thread; RoundDigits writes at most one digit in place)
        [ThreadStatic] private static char[]? t_digits;

        // the group sizes of a read-only NumberFormatInfo (the property copies its array each time;
        // a writable one is read each time, as it may change)
        private sealed class GroupSizes
        {
            public readonly NumberFormatInfo Info;
            public readonly int[] Number, Currency, Percent;

            public GroupSizes(NumberFormatInfo nfi)
            {
                Info = nfi;
                Number = nfi.NumberGroupSizes;
                Currency = nfi.CurrencyGroupSizes;
                Percent = nfi.PercentGroupSizes;
            }
        }

        private static volatile GroupSizes? s_groupSizes;

        // a thread's StringBuilder for short results (as .NET's StringBuilderCache)
        [ThreadStatic] private static StringBuilder? t_builder;

        private static StringBuilder Builder(long capacity)
        {
            if (capacity > 360) return new StringBuilder((int)Math.Min(capacity, int.MaxValue / 2));
            var sb = t_builder ??= new StringBuilder(360);
            sb.Clear();
            return sb;
        }

        private static int[] Sizes(NumberFormatInfo nfi, char kind)
        {
            if (!nfi.IsReadOnly) return kind == 'N' ? nfi.NumberGroupSizes : kind == 'C' ? nfi.CurrencyGroupSizes : nfi.PercentGroupSizes;
            var g = s_groupSizes;
            if (g is null || !ReferenceEquals(g.Info, nfi)) s_groupSizes = g = new GroupSizes(nfi);
            return kind == 'N' ? g.Number : kind == 'C' ? g.Currency : g.Percent;
        }

        private DigitBuffer ToDigitBuffer()
        {
            if (IsZero) return new DigitBuffer { Digits = t_digits ??= new char[40], Count = 0, Position = -(long)Scale };
            char[] digits;
            if (_big is null && _hi == 0)
            {
                Span<char> tmp = stackalloc char[20];
                int p = 20;
                ulong v = _lo;
                do
                {
                    ulong q = v / 10;
                    tmp[--p] = (char)('0' + (int)(v - q * 10));
                    v = q;
                } while (v != 0);
                digits = t_digits ??= new char[40];
                tmp.Slice(p).CopyTo(digits);
                return new DigitBuffer { Digits = digits, Count = 20 - p, Position = 20 - p - (long)Scale, Negative = IsNegative };
            }
            else digits = MagnitudeDigits().ToCharArray();
            return new DigitBuffer { Digits = digits, Count = digits.Length, Position = digits.Length - (long)Scale, Negative = IsNegative };
        }

        // keeps the first pos digits, half away from zero; trailing zeros go; zero has no sign
        private static void RoundDigits(ref DigitBuffer b, long pos)
        {
            int i = pos <= 0 ? 0 : (int)Math.Min(pos, b.Count);
            if (i == pos && i < b.Count && b.Digits[i] >= '5')
            {
                while (i > 0 && b.Digits[i - 1] == '9') i--;
                if (i > 0) b.Digits[i - 1]++;
                else
                {
                    b.Position++;   // 9.99 to 10.0
                    b.Digits[0] = '1';
                    i = 1;
                }
            }
            else
            {
                while (i > 0 && b.Digits[i - 1] == '0') i--;
            }
            if (i == 0)
            {
                b.Negative = false;
                b.Position = 0;
            }
            b.Count = i;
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

        private string FormatWith(string format, NumberFormatInfo nfi)
        {
            if (!IsStandardFormat(format, out char kind, out int precision)) return FormatCustom(format, nfi);
            switch (kind)
            {
                case 'G': case 'g': case 'R': case 'r':
                    if (precision < 0) return FormatDefault(nfi, kind == 'g' || kind == 'r' ? 'e' : 'E');
                    return FormatGeneral(precision, kind == 'g' || kind == 'r' ? 'e' : 'E', nfi);
                case 'F': case 'f': case 'N': case 'n': case 'C': case 'c': case 'P': case 'p':
                    return FormatFixedKind((char)(kind & ~0x20), precision, nfi);
                case 'E': case 'e':
                    return FormatScientific(kind, precision, nfi);
                default:
                    throw new FormatException($"Format '{format}' is not supported for FullDecimal.");
            }
        }

        // "Gn": n significant digits (n = 0: every one, at least decimal's 29), trailing zeros
        // removed, scientific when the exponent is ≥ n or below −4
        private string FormatGeneral(int precision, char exponentChar, NumberFormatInfo nfi)
        {
            var b = ToDigitBuffer();
            int maxDigits = precision > 0 ? precision : Math.Max(29, b.Count);
            RoundDigits(ref b, maxDigits);
            var sb = Builder(b.Count + 16L);
            if (b.Negative) sb.Append(nfi.NegativeSign);
            long digPos = b.Position;
            bool scientific = false;
            if (digPos > maxDigits || digPos < -3)
            {
                digPos = 1;
                scientific = true;
            }
            int k = 0;
            if (digPos > 0)
            {
                do sb.Append(k < b.Count ? b.Digits[k++] : '0');
                while (--digPos > 0);
            }
            else sb.Append('0');
            if (k < b.Count || digPos < 0)
            {
                sb.Append(nfi.NumberDecimalSeparator);
                while (digPos < 0)
                {
                    sb.Append('0');
                    digPos++;
                }
                sb.Append(b.Digits, k, b.Count - k);
            }
            if (scientific) AppendExponent(sb, nfi, b.Position - 1, exponentChar, 2, true);
            return sb.ToString();
        }

        // "E": one digit, the separator, n digits (6 by default), the exponent with three digits at least
        private string FormatScientific(char kind, int precision, NumberFormatInfo nfi)
        {
            int p = precision >= 0 ? precision : 6;
            var b = ToDigitBuffer();
            RoundDigits(ref b, p + 1L);
            var sb = Builder(p + 16L);
            if (b.Negative) sb.Append(nfi.NegativeSign);
            int k = 0;
            sb.Append(b.Count > 0 ? b.Digits[k++] : '0');
            if (p > 0)
            {
                sb.Append(nfi.NumberDecimalSeparator);
                int n = Math.Min(p, b.Count - k);
                sb.Append(b.Digits, k, n).Append('0', p - n);
            }
            AppendExponent(sb, nfi, b.Count == 0 ? 0 : b.Position - 1, kind, 3, true);
            return sb.ToString();
        }

        private static void AppendExponent(StringBuilder sb, NumberFormatInfo nfi, long value, char exponentChar, int minDigits, bool positiveSign)
        {
            sb.Append(exponentChar);
            if (value < 0)
            {
                sb.Append(nfi.NegativeSign);
                value = -value;
            }
            else if (positiveSign) sb.Append(nfi.PositiveSign);
            string s = value.ToString(CultureInfo.InvariantCulture);
            if (s.Length < minDigits) sb.Append('0', minDigits - s.Length);
            sb.Append(s);
        }

        // the patterns of decimal and the integer types: '#' the number, '-' the negative sign,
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

        // "F", "N", "C", "P": n decimals (the culture's count by default), "P" times 100
        private string FormatFixedKind(char kind, int precision, NumberFormatInfo nfi)
        {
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
                    sizes = Sizes(nfi, 'N'); group = nfi.NumberGroupSeparator; separator = nfi.NumberDecimalSeparator;
                    break;
                case 'C':
                    decimals = precision >= 0 ? precision : nfi.CurrencyDecimalDigits;
                    sizes = Sizes(nfi, 'C'); group = nfi.CurrencyGroupSeparator; separator = nfi.CurrencyDecimalSeparator;
                    break;
                default:
                    decimals = precision >= 0 ? precision : nfi.PercentDecimalDigits;
                    sizes = Sizes(nfi, 'P'); group = nfi.PercentGroupSeparator; separator = nfi.PercentDecimalSeparator;
                    break;
            }
            var b = ToDigitBuffer();
            if (kind == 'P') b.Position += 2;
            RoundDigits(ref b, b.Position + decimals);
            CheckDigits(Math.Max(b.Position, 1) + decimals);

            bool negative = b.Negative;
            string pattern = kind switch
            {
                'F' => negative ? "-#" : "#",
                'N' => negative ? NegativeNumber[nfi.NumberNegativePattern] : "#",
                'C' => negative ? NegativeCurrency[nfi.CurrencyNegativePattern] : PositiveCurrency[nfi.CurrencyPositivePattern],
                _ => negative ? NegativePercent[nfi.PercentNegativePattern] : PositivePercent[nfi.PercentPositivePattern],
            };
            var sb = Builder(Math.Max(b.Position, 1) * 2 + decimals + 16);
            foreach (char c in pattern)
            {
                switch (c)
                {
                    case '#': AppendFixed(sb, ref b, decimals, sizes, group, separator); break;
                    case '-': sb.Append(nfi.NegativeSign); break;
                    case '$': sb.Append(nfi.CurrencySymbol); break;
                    case '%': sb.Append(nfi.PercentSymbol); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        // the integer digits in groups, the separator, the decimals: decimal's fixed form
        private static void AppendFixed(StringBuilder sb, ref DigitBuffer b, int decimals, int[]? sizes, string group, string separator)
        {
            int k = 0;
            long digPos = b.Position;
            if (digPos > 0)
            {
                int n = (int)digPos;
                int have = Math.Min(n, b.Count);
                if (sizes == null || sizes.Length == 0 || group.Length == 0 || sizes[0] <= 0 || n <= sizes[0])
                {
                    sb.Append(b.Digits, 0, have).Append('0', n - have);
                }
                else if (sizes.Length == 1)
                {
                    // one size, repeated: the first group takes the rest
                    int size = sizes[0];
                    int first = n % size == 0 ? size : n % size;
                    for (int from = 0, to = first; from < n; from = to, to += size)
                    {
                        int realEnd = Math.Min(to, have);
                        if (realEnd > from) sb.Append(b.Digits, from, realEnd - from);
                        if (to > Math.Max(from, have)) sb.Append('0', to - Math.Max(from, have));
                        if (to < n) sb.Append(group);
                    }
                }
                else
                {
                    // the group boundaries from the right: sizes[0], sizes[1], ..., the last size repeated; a size 0 ends them
                    var cuts = new List<int>(n / Math.Max(1, sizes[sizes.Length - 1]) + 2);
                    int pos = n, index = 0, size = sizes[0];
                    while (size > 0 && pos - size > 0)
                    {
                        pos -= size;
                        cuts.Add(pos);
                        if (index < sizes.Length - 1) size = sizes[++index];
                    }
                    int from = 0;
                    for (int i = cuts.Count; i >= 0; i--)
                    {
                        int to = i > 0 ? cuts[i - 1] : n;
                        int realEnd = Math.Min(to, have);
                        if (realEnd > from) sb.Append(b.Digits, from, realEnd - from);
                        if (to > Math.Max(from, have)) sb.Append('0', to - Math.Max(from, have));
                        if (i > 0) sb.Append(group);
                        from = to;
                    }
                }
                k = have;
            }
            else sb.Append('0');
            if (decimals > 0)
            {
                sb.Append(separator);
                int left = decimals;
                if (digPos < 0)
                {
                    int zeros = (int)Math.Min(-digPos, left);
                    sb.Append('0', zeros);
                    left -= zeros;
                }
                int m = Math.Min(left, b.Count - k);
                sb.Append(b.Digits, k, m).Append('0', left - m);
            }
        }

        // ---- custom formats ----

        // the start of section 1 (negative) or 2 (zero), or 0 when the format has no such section
        // or it is empty
        private static int FindSection(string format, int section)
        {
            if (section == 0) return 0;
            int src = 0;
            while (true)
            {
                if (src >= format.Length) return 0;
                char ch = format[src++];
                switch (ch)
                {
                    case '\'':
                    case '"':
                        while (src < format.Length && format[src] != '\0' && format[src++] != ch) { }
                        break;
                    case '\\':
                        if (src < format.Length && format[src] != '\0') src++;
                        break;
                    case ';':
                        if (--section != 0) break;
                        if (src < format.Length && format[src] != '\0' && format[src] != ';') return src;
                        return 0;
                    case '\0':
                        return 0;
                }
            }
        }

        // '0' and '#' digit places, '.', ',' (groups, or scaling by 1000 before the point),
        // '%' and '‰' (times 100, 1000), E0 / E+0 / E-0 (scientific), quotes, '\', sections
        private string FormatCustom(string format, NumberFormatInfo nfi)
        {
            var b = ToDigitBuffer();
            int section = FindSection(format, b.Count == 0 ? 2 : b.Negative ? 1 : 0);
            int digitCount, decimalPos, firstDigit, lastDigit, scaleAdjust, thousandPos, thousandCount;
            bool thousandSeps, scientific;
            while (true)
            {
                digitCount = 0;
                decimalPos = -1;
                firstDigit = int.MaxValue;
                lastDigit = 0;
                scientific = false;
                thousandPos = -1;
                thousandCount = 0;
                thousandSeps = false;
                scaleAdjust = 0;
                int src = section;
                while (src < format.Length)
                {
                    char ch = format[src++];
                    if (ch == '\0' || ch == ';') break;
                    switch (ch)
                    {
                        case '#':
                            digitCount++;
                            break;
                        case '0':
                            if (firstDigit == int.MaxValue) firstDigit = digitCount;
                            digitCount++;
                            lastDigit = digitCount;
                            break;
                        case '.':
                            if (decimalPos < 0) decimalPos = digitCount;
                            break;
                        case ',':
                            if (digitCount > 0 && decimalPos < 0)
                            {
                                if (thousandPos >= 0)
                                {
                                    if (thousandPos == digitCount)
                                    {
                                        thousandCount++;
                                        break;
                                    }
                                    thousandSeps = true;
                                }
                                thousandPos = digitCount;
                                thousandCount = 1;
                            }
                            break;
                        case '%':
                            scaleAdjust += 2;
                            break;
                        case '‰':
                            scaleAdjust += 3;
                            break;
                        case '\'':
                        case '"':
                            while (src < format.Length && format[src] != '\0' && format[src++] != ch) { }
                            break;
                        case '\\':
                            if (src < format.Length && format[src] != '\0') src++;
                            break;
                        case 'E':
                        case 'e':
                            if ((src < format.Length && format[src] == '0')
                                || (src + 1 < format.Length && (format[src] == '+' || format[src] == '-') && format[src + 1] == '0'))
                            {
                                while (++src < format.Length && format[src] == '0') { }
                                scientific = true;
                            }
                            break;
                    }
                }
                if (decimalPos < 0) decimalPos = digitCount;
                if (thousandPos >= 0)
                {
                    if (thousandPos == decimalPos) scaleAdjust -= thousandCount * 3;
                    else thousandSeps = true;
                }
                if (b.Count != 0)
                {
                    b.Position += scaleAdjust;
                    long pos = scientific ? digitCount : b.Position + digitCount - decimalPos;
                    RoundDigits(ref b, pos);
                    if (b.Count == 0)
                    {
                        int i = FindSection(format, 2);
                        if (i != section)
                        {
                            section = i;
                            continue;
                        }
                    }
                }
                else
                {
                    b.Negative = false;
                    b.Position = 0;
                }
                break;
            }

            firstDigit = firstDigit < decimalPos ? decimalPos - firstDigit : 0;
            lastDigit = lastDigit > decimalPos ? decimalPos - lastDigit : 0;
            long digPos, adjust;
            if (scientific)
            {
                digPos = decimalPos;
                adjust = 0;
            }
            else
            {
                digPos = Math.Max(b.Position, decimalPos);
                adjust = b.Position - decimalPos;
                CheckDigits(digPos);
            }

            // where the group separators go: after the digit whose place (counted from the point) is one more
            List<long>? separators = null;
            int separatorIndex = -1;
            if (thousandSeps)
            {
                int[] groupDigits = nfi.NumberGroupSizes;
                int groupSizeIndex = 0;
                long groupTotal = groupDigits.Length != 0 ? groupDigits[0] : 0;
                int groupSize = (int)groupTotal;
                long totalDigits = digPos + (adjust < 0 ? adjust : 0);
                long numDigits = firstDigit > totalDigits ? firstDigit : totalDigits;
                separators = new List<long>();
                while (numDigits > groupTotal)
                {
                    if (groupSize == 0) break;
                    separators.Add(groupTotal);
                    if (groupSizeIndex < groupDigits.Length - 1) groupSize = groupDigits[++groupSizeIndex];
                    groupTotal += groupSize;
                }
                separatorIndex = separators.Count - 1;
            }

            var sb = Builder((long)format.Length + b.Count + 16);
            if (b.Negative && section == 0 && b.Position != 0) sb.Append(nfi.NegativeSign);
            bool decimalWritten = false;
            int k = 0;
            int s = section;
            while (s < format.Length)
            {
                char ch = format[s++];
                if (ch == '\0' || ch == ';') break;
                if (adjust > 0 && (ch == '#' || ch == '0' || ch == '.'))
                {
                    // the digits in front of the format's places
                    while (adjust > 0)
                    {
                        sb.Append(k < b.Count ? b.Digits[k++] : '0');
                        if (thousandSeps && digPos > 1 && separatorIndex >= 0 && digPos == separators![separatorIndex] + 1)
                        {
                            sb.Append(nfi.NumberGroupSeparator);
                            separatorIndex--;
                        }
                        digPos--;
                        adjust--;
                    }
                }
                switch (ch)
                {
                    case '#':
                    case '0':
                        {
                            char c;
                            if (adjust < 0)
                            {
                                adjust++;
                                c = digPos <= firstDigit ? '0' : '\0';
                            }
                            else
                            {
                                c = k < b.Count ? b.Digits[k++] : digPos > lastDigit ? '0' : '\0';
                            }
                            if (c != '\0')
                            {
                                sb.Append(c);
                                if (thousandSeps && digPos > 1 && separatorIndex >= 0 && digPos == separators![separatorIndex] + 1)
                                {
                                    sb.Append(nfi.NumberGroupSeparator);
                                    separatorIndex--;
                                }
                            }
                            digPos--;
                            break;
                        }
                    case '.':
                        if (digPos != 0 || decimalWritten) break;
                        if (lastDigit < 0 || (decimalPos < digitCount && k < b.Count))
                        {
                            sb.Append(nfi.NumberDecimalSeparator);
                            decimalWritten = true;
                        }
                        break;
                    case '‰':
                        sb.Append(nfi.PerMilleSymbol);
                        break;
                    case '%':
                        sb.Append(nfi.PercentSymbol);
                        break;
                    case ',':
                        break;
                    case '\'':
                    case '"':
                        while (s < format.Length && format[s] != '\0' && format[s] != ch) sb.Append(format[s++]);
                        if (s < format.Length && format[s] != '\0') s++;
                        break;
                    case '\\':
                        if (s < format.Length && format[s] != '\0') sb.Append(format[s++]);
                        break;
                    case 'E':
                    case 'e':
                        {
                            bool positiveSign = false;
                            int zeros = 0;
                            if (scientific)
                            {
                                if (s < format.Length && format[s] == '0') zeros++;
                                else if (s + 1 < format.Length && format[s] == '+' && format[s + 1] == '0') positiveSign = true;
                                else if (s + 1 < format.Length && format[s] == '-' && format[s + 1] == '0') { }
                                else
                                {
                                    sb.Append(ch);
                                    break;
                                }
                                while (++s < format.Length && format[s] == '0') zeros++;
                                if (zeros > 10) zeros = 10;
                                long exponent = b.Count == 0 ? 0 : b.Position - decimalPos;
                                AppendExponent(sb, nfi, exponent, ch, zeros, positiveSign);
                                scientific = false;
                            }
                            else
                            {
                                sb.Append(ch);
                                if (s < format.Length)
                                {
                                    if (format[s] == '+' || format[s] == '-') sb.Append(format[s++]);
                                    while (s < format.Length && format[s] == '0') sb.Append(format[s++]);
                                }
                            }
                            break;
                        }
                    default:
                        sb.Append(ch);
                        break;
                }
            }
            if (b.Negative && section == 0 && b.Position == 0 && sb.Length > 0) sb.Insert(0, nfi.NegativeSign);
            return sb.ToString();
        }
    }
}
