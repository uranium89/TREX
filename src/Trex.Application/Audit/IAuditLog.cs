using Trex.Domain.Audit;

namespace Trex.Application.Audit;

/// <summary>
/// Append-only audit store. Implementations must never expose update or delete operations.
/// </summary>
public interface IAuditLog
{
    Task<AuditEntry> AppendAsync(AuditEntryDraft draft, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuditEntry>> ReadAsync(
        string tenantId,
        string? engagementId = null,
        CancellationToken cancellationToken = default);

    Task<AuditVerificationResult> VerifyAsync(string tenantId, CancellationToken cancellationToken = default);
}