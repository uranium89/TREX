using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

namespace Trex.Infrastructure.Observability;

/// <summary>
/// Structured JSON console formatter that redacts the message, exception text, attributes,
/// and common scope shapes through <see cref="SensitiveDataRedactor"/> before writing.
/// </summary>
public sealed class RedactingJsonConsoleFormatter : ConsoleFormatter
{
    public const string FormatterName = "trex-json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IOptionsMonitor<JsonConsoleFormatterOptions> _options;

    public RedactingJsonConsoleFormatter(
        IOptionsMonitor<JsonConsoleFormatterOptions> options)
        : base(FormatterName)
    {
        _options = options;
    }

    public override void Write<TState>(
        in LogEntry<TState> logEntry,
        IExternalScopeProvider? scopeProvider,
        TextWriter textWriter)
    {
        ArgumentNullException.ThrowIfNull(textWriter);

        var options = _options.CurrentValue;
        var timestamp = options.UseUtcTimestamp ? DateTimeOffset.UtcNow : DateTimeOffset.Now;
        var message = logEntry.Formatter(logEntry.State, logEntry.Exception);

        var payload = new Dictionary<string, object?>
        {
            ["Timestamp"] = timestamp.ToString(
                options.TimestampFormat ?? "O",
                CultureInfo.InvariantCulture),
            ["LogLevel"] = logEntry.LogLevel.ToString(),
            ["Category"] = logEntry.Category,
            ["EventId"] = logEntry.EventId.Id,
            ["Message"] = SensitiveDataRedactor.Redact(message)
        };

        if (logEntry.EventId.Name is not null)
        {
            payload["EventName"] = logEntry.EventId.Name;
        }

        if (logEntry.Exception is not null)
        {
            payload["Exception"] = SensitiveDataRedactor.Redact(logEntry.Exception.ToString());
        }

        var scopes = new List<object?>();
        scopeProvider?.ForEachScope(
            (scope, state) => ((List<object?>)state!).Add(RedactScope(scope)),
            scopes);

        if (scopes.Count > 0)
        {
            payload["Scopes"] = scopes;
        }

        textWriter.Write(JsonSerializer.Serialize(payload, SerializerOptions));
        textWriter.WriteLine();
    }

    private static object? RedactScope(object? scope)
    {
        return scope switch
        {
            null => null,
            string text => SensitiveDataRedactor.Redact(text),
            IEnumerable<KeyValuePair<string, object?>> values => values
                .Select(value => new KeyValuePair<string, object?>(
                    value.Key,
                    SensitiveDataRedactor.RedactValue(value.Key, value.Value)))
                .ToList(),
            _ => SensitiveDataRedactor.Redact(scope.ToString())
        };
    }
}