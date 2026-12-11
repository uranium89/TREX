using Trex.Application.Time;

namespace Trex.Infrastructure.Time;

/// <summary>Production clock. Tests inject a deterministic implementation.</summary>
public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}