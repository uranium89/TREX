namespace Trex.Domain.Governance;

/// <summary>
/// Trusted classification of an assessment action. Model output cannot assign its own class;
/// classification comes from the tool/action registry.
/// </summary>
public enum ActionClass
{
    Passive,
    ActiveRead,
    ActiveIntrusive,
    Destructive
}