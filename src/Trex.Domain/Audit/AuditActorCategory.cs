namespace Trex.Domain.Audit;

/// <summary>
/// Describes who produced an audited decision. Human and system actors are never inferred
/// from model output; callers must supply the category from trusted context.
/// </summary>
public enum AuditActorCategory
{
    Human,
    Rule,
    Model,
    System,
    ServiceAccount
}