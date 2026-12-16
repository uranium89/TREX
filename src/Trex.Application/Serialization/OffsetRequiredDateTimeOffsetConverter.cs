using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Trex.Application.Serialization;

/// <summary>
/// Requires an explicit UTC offset on ISO-8601 timestamps. Without one,
/// System.Text.Json assumes the server's local zone, which silently disagrees with
/// fields such as the RoE time zone declaration.
/// </summary>
public sealed class OffsetRequiredDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Expected an ISO-8601 timestamp string.");
        }

        var text = reader.GetString();
        if (string.IsNullOrWhiteSpace(text)
            || !HasExplicitOffset(text)
            || !DateTimeOffset.TryParse(
                text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
        {
            throw new JsonException(
                "Timestamp must be ISO-8601 with an explicit UTC offset, for example 2026-01-01T00:00:00Z.");
        }

        return value;
    }

    public override void Write(
        Utf8JsonWriter writer,
        DateTimeOffset value,
        JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToString("O", CultureInfo.InvariantCulture));
    }

    private static bool HasExplicitOffset(string text)
    {
        if (text.EndsWith('Z') || text.EndsWith('z'))
        {
            return true;
        }

        // Accept both ±HH:MM and ±HHMM after the time component.
        var separator = text.LastIndexOfAny(['+', '-']);
        if (separator <= 0 || separator < text.IndexOf('T', StringComparison.Ordinal))
        {
            return false;
        }

        var offset = text[separator..];
        return offset.Length is 5 or 6
            && char.IsDigit(offset[1])
            && char.IsDigit(offset[2])
            && (offset.Length == 5
                ? char.IsDigit(offset[3]) && char.IsDigit(offset[4])
                : offset[3] == ':' && char.IsDigit(offset[4]) && char.IsDigit(offset[5]));
    }
}