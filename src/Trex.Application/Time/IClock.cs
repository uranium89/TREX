namespace Trex.Application.Time;

/// <summary>Abstracts wall-clock time so time-window behavior is deterministic in tests.</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}