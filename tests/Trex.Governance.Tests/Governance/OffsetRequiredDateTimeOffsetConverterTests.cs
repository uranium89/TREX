using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Governance.Contracts;
using Trex.Application.Serialization;

namespace Trex.Governance.Tests.Governance;

public sealed class OffsetRequiredDateTimeOffsetConverterTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Theory]
    [InlineData("2026-12-11T10:00:00Z")]
    [InlineData("2026-12-11T10:00:00+02:00")]
    [InlineData("2026-12-11T10:00:00-0500")]
    public void Explicit_offsets_are_accepted(string timestamp)
    {
        var request = Parse(timestamp, "2026-12-12T10:00:00Z");

        Assert.Equal(
            DateTimeOffset.Parse(timestamp, System.Globalization.CultureInfo.InvariantCulture),
            request.ValidFromUtc);
    }

    [Theory]
    [InlineData("2026-12-11T10:00:00")]
    [InlineData("2026-12-11 10:00:00")]
    [InlineData("not-a-timestamp")]
    public void Offset_less_or_invalid_timestamps_are_rejected(string timestamp)
    {
        Assert.Throws<JsonException>(() => Parse(timestamp, "2026-12-12T10:00:00Z"));
        Assert.Throws<JsonException>(() => Parse("2026-12-11T10:00:00Z", timestamp));
    }

    [Fact]
    public void Converter_round_trips_with_an_offset()
    {
        var converter = new OffsetRequiredDateTimeOffsetConverter();
        var options = new JsonSerializerOptions();
        options.Converters.Add(converter);
        var value = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.FromHours(2));

        var json = JsonSerializer.Serialize(value, options);
        var parsed = JsonSerializer.Deserialize<DateTimeOffset>(json, options);

        Assert.Equal(value, parsed);
    }

    private static CreateRoeRequest Parse(string validFrom, string validUntil) =>
        JsonSerializer.Deserialize<CreateRoeRequest>(
            $$"""
            {
              "authorizingParty": "Lab owner",
              "documentHash": "{{new string('a', 64)}}",
              "signatureMetadata": "local test",
              "validFromUtc": "{{validFrom}}",
              "validUntilUtc": "{{validUntil}}",
              "timeZoneId": "UTC",
              "allowRules": ["127.0.0.1"],
              "denyRules": [],
              "permittedActionClasses": [0, 1],
              "rateLimits": [{ "name": "default", "maxActions": 60, "windowSeconds": 60 }]
            }
            """,
            Options)!;
}