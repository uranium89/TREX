namespace Trex.Domain.Governance;

/// <summary>A named, bounded action budget for an engagement.</summary>
public sealed record RateLimit
{
    private RateLimit(string name, int maxActions, TimeSpan window)
    {
        Name = name;
        MaxActions = maxActions;
        Window = window;
    }

    public string Name { get; }

    public int MaxActions { get; }

    public TimeSpan Window { get; }

    public static RateLimit Create(string name, int maxActions, TimeSpan window)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name, nameof(name));
        var trimmed = name.Trim();
        if (trimmed.Length > 100)
        {
            throw new ArgumentException("Rate limit name must be at most 100 characters.", nameof(name));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(maxActions, 1);
        if (window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window), "Rate limit window must be positive.");
        }

        return new RateLimit(trimmed, maxActions, window);
    }

    /// <summary>Used by persistence rehydration; callers should use <see cref="Create"/>.</summary>
    public static RateLimit Rehydrate(string name, int maxActions, TimeSpan window) =>
        new(name, maxActions, window);
}