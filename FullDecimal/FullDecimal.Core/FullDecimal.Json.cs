using System;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FullNumerics
{
    // System.Text.Json (design Q6, stage 10; on every target since Q17: the netstandard2.0 build takes
    // the System.Text.Json package): as FullInt's converter, a FullDecimal is written as a
    // JSON string of its stable invariant text ("1.50", "1E+3"), so that readers with double numbers
    // (JavaScript) do not round it and the scale survives; a string or a number is read, with the
    // scale as written ("1.50" and 1.50 both give scale 2).
    [JsonConverter(typeof(FullDecimalJsonConverter))]
    public readonly partial struct FullDecimal
    {
    }

    /// <summary>
    /// System.Text.Json: a FullDecimal is written as a JSON string of its invariant text ("1.50",
    /// "1E+3": value and scale survive, also for readers with double numbers); a string or a number is
    /// read (invariant: a sign, digits with a point, an exponent).
    /// </summary>
    public sealed class FullDecimalJsonConverter : JsonConverter<FullDecimal>
    {
        private const NumberStyles Style = NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite |
                                           NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;

        public override FullDecimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            string? text;
            if (reader.TokenType == JsonTokenType.String)
            {
                text = reader.GetString();
            }
            else if (reader.TokenType == JsonTokenType.Number)
            {
                text = reader.HasValueSequence
                    ? Encoding.UTF8.GetString(System.Buffers.BuffersExtensions.ToArray(reader.ValueSequence))
                    : Encoding.UTF8.GetString(reader.ValueSpan.ToArray());
            }
            else
            {
                throw new JsonException($"A FullDecimal is a string or a number, not {reader.TokenType}.");
            }
            if (text is null || !FullDecimal.TryParse(text, Style, CultureInfo.InvariantCulture, out var result))
                throw new JsonException("The value is not a decimal number.");
            return result;
        }

        public override void Write(Utf8JsonWriter writer, FullDecimal value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));

        // as a dictionary key: the same text
        public override FullDecimal ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            string? text = reader.GetString();
            if (text is null || !FullDecimal.TryParse(text, Style, CultureInfo.InvariantCulture, out var result))
                throw new JsonException("The key is not a decimal number.");
            return result;
        }

        public override void WriteAsPropertyName(Utf8JsonWriter writer, FullDecimal value, JsonSerializerOptions options) =>
            writer.WritePropertyName(value.ToString(CultureInfo.InvariantCulture));
    }
}
