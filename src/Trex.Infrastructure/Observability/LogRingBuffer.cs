using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

using Trex.Application.SystemSettings;

namespace Trex.Infrastructure.Observability;

/// <summary>Bounded, thread-safe buffer of already-redacted log entries for the operator UI.</summary>
public sealed class LogRingBuffer(int capacity = 1000)
{
    private readonly ConcurrentQueue<SystemLogEntry> _entries = new();
    private long _sequence;

    public int Capacity { get; } = Math.Clamp(capacity, 100, 10_000);

    public long Add(DateTimeOffset timestampUtc, string level, string category, string message)
    {
        var sequence = Interlocked.Increment(ref _sequence);
        _entries.Enqueue(new SystemLogEntry(
            sequence,
            timestampUtc,
            level,
            SensitiveDataRedactor.Redact(category) ?? string.Empty,
            SensitiveDataRedactor.Redact(message) ?? string.Empty));
        while (_entries.Count > Capacity && _entries.TryDequeue(out _))
        {
        }

        return sequence;
    }

    public IReadOnlyList<SystemLogEntry> Snapshot(
        long afterSequence = 0,
        string? level = null,
        string? query = null,
        int limit = 200)
    {
        IEnumerable<SystemLogEntry> items = _entries.OrderBy(entry => entry.Sequence);
        if (afterSequence > 0)
        {
            items = items.Where(entry => entry.Sequence > afterSequence);
        }

        if (!string.IsNullOrWhiteSpace(level))
        {
            items = items.Where(entry =>
                string.Equals(entry.Level, level, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            items = items.Where(entry =>
                entry.Message.Contains(query, StringComparison.OrdinalIgnoreCase)
                || entry.Category.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        return items.TakeLast(Math.Clamp(limit, 1, 500)).ToArray();
    }

    public void Clear() => _entries.Clear();
}

public sealed class RingBufferLoggerProvider(LogRingBuffer buffer) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) =>
        new RingBufferLogger(buffer, categoryName);

    public void Dispose()
    {
    }

    private sealed class RingBufferLogger(LogRingBuffer buffer, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var message = formatter(state, exception);
            buffer.Add(DateTimeOffset.UtcNow, logLevel.ToString(), category, message);
        }
    }
}