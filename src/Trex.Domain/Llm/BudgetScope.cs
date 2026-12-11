namespace Trex.Domain.Llm;

/// <summary>Accounting scope: whole engagement or one worker run.</summary>
public enum BudgetScope
{
    Engagement,
    Worker
}

public enum BudgetReservationStatus
{
    Reserved,
    Reconciled
}