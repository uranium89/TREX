using Microsoft.Extensions.Logging;

using Trex.Infrastructure.Observability;

namespace Trex.Infrastructure.Tests.Observability;

public sealed class LogRingBufferTests
{
    [Fact]
    public void Logger_provider_redacts_secrets_before_buffering()
    {
        var buffer = new LogRingBuffer(100);
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(
            new RingBufferLoggerProvider(buffer)));
        var logger = factory.CreateLogger("trex.test");

        logger.LogError("Authorization: Bearer supersecrettoken password=supersecret");

        var entries = buffer.Snapshot();
        Assert.Single(entries);
        Assert.Contains("[REDACTED]", entries[0].Message);
        Assert.DoesNotContain("supersecrettoken", entries[0].Message);
        Assert.DoesNotContain("supersecret", entries[0].Message);
    }

    [Fact]
    public void Snapshot_filters_by_level_query_and_sequence()
    {
        var buffer = new LogRingBuffer(100);
        var first = buffer.Add(DateTimeOffset.UtcNow, "Information", "planner", "planned one");
        buffer.Add(DateTimeOffset.UtcNow, "Warning", "guard", "policy warn");
        buffer.Add(DateTimeOffset.UtcNow, "Error", "worker", "tool failed");

        var warnings = buffer.Snapshot(afterSequence: first, level: "Warning");
        Assert.Single(warnings);
        Assert.Equal("policy warn", warnings[0].Message);

        var search = buffer.Snapshot(query: "tool");
        Assert.Single(search);
        Assert.Equal("Error", search[0].Level);
    }
}