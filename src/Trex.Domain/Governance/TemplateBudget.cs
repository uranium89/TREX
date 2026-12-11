namespace Trex.Domain.Governance;

/// <summary>Non-authorizing budget defaults stored on a template.</summary>
public sealed record TemplateBudget
{
    private TemplateBudget(int maxActions, int maxTokens, TimeSpan maxDuration)
    {
        MaxActions = maxActions;
        MaxTokens = maxTokens;
        MaxDuration = maxDuration;
    }

    public int MaxActions { get; }

    public int MaxTokens { get; }

    public TimeSpan MaxDuration { get; }

    public static TemplateBudget Create(int maxActions, int maxTokens, TimeSpan maxDuration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxActions, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxTokens, 1);
        if (maxDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDuration), "Max duration must be positive.");
        }

        return new TemplateBudget(maxActions, maxTokens, maxDuration);
    }

    public static TemplateBudget Rehydrate(int maxActions, int maxTokens, TimeSpan maxDuration) =>
        new(maxActions, maxTokens, maxDuration);
}