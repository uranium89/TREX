using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Trex.Infrastructure.Observability;

/// <summary>
/// Sanitizes OpenTelemetry log records before any exporter sees them. Applied to every
/// attribute and to the formatted body.
/// </summary>
public sealed class RedactingLogProcessor : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (data.Attributes is { } attributes)
        {
            data.Attributes = attributes
                .Select(attribute => new KeyValuePair<string, object?>(
                    attribute.Key,
                    SensitiveDataRedactor.RedactValue(attribute.Key, attribute.Value)))
                .ToList();
        }

        data.FormattedMessage = SensitiveDataRedactor.Redact(data.FormattedMessage);

        if (data.Body is string body)
        {
            data.Body = SensitiveDataRedactor.Redact(body);
        }
    }
}