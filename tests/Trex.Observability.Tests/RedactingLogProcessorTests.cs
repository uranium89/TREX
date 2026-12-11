using Microsoft.Extensions.Logging;

using OpenTelemetry;
using OpenTelemetry.Logs;

using Trex.Infrastructure.Observability;

namespace Trex.Observability.Tests;

public sealed class RedactingLogProcessorTests
{
    [Fact]
    public void Exported_log_records_do_not_contain_secrets_or_target_data()
    {
        var exported = new List<LogRecord>();

        var loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Trace);
            builder.AddOpenTelemetry(options =>
            {
                options.IncludeFormattedMessage = true;
                options.IncludeScopes = true;
                options.AddProcessor(new RedactingLogProcessor());
                options.AddInMemoryExporter(exported);
            });
        });

        var logger = loggerFactory.CreateLogger("Trex.Observability.Tests");

        using (logger.BeginScope(new Dictionary<string, object?>
        {
            ["password"] = "scope-secret",
            ["target"] = "10.0.0.5"
        }))
        {
            logger.LogInformation(
                "Connecting with password={Password} to target={Target} using Authorization: Bearer abc.def.ghi",
                "hunter2",
                "10.0.0.5");
        }

        loggerFactory.Dispose();

        var record = Assert.Single(exported);
        var attributes = string.Join(
            " | ",
            (record.Attributes ?? []).Select(attribute => $"{attribute.Key}={attribute.Value}"));
        var combined = $"{record.FormattedMessage} | {attributes}";

        Assert.DoesNotContain("hunter2", combined, StringComparison.Ordinal);
        Assert.DoesNotContain("scope-secret", combined, StringComparison.Ordinal);
        Assert.DoesNotContain("10.0.0.5", combined, StringComparison.Ordinal);
        Assert.DoesNotContain("abc.def.ghi", combined, StringComparison.Ordinal);
        Assert.Contains(SensitiveDataRedactor.RedactedValue, combined, StringComparison.Ordinal);
    }
}