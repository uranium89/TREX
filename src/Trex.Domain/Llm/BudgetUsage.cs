namespace Trex.Domain.Llm;

/// <summary>Persisted usage for one accounting row.</summary>
public sealed record BudgetUsage(
    BudgetScope Scope,
    string WorkerId,
    long TokenCap,
    long TurnCap,
    long TokensUsed,
    long TurnsUsed)
{
    public long TokensRemaining => Math.Max(0, TokenCap - TokensUsed);

    public long TurnsRemaining => Math.Max(0, TurnCap - TurnsUsed);
}