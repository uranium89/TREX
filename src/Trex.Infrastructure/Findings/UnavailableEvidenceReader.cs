using Trex.Application.Evidence;
using Trex.Domain.Evidence;

namespace Trex.Infrastructure.Findings;

/// <summary>
/// Fail-closed reader used when the evidence encryption pipeline is not configured. Listing
/// and severity review still work; verification/retest with evidence fails explicitly.
/// </summary>
public sealed class UnavailableEvidenceReader : IEvidenceReader
{
    public Task<EvidenceContent> ReadAsync(
        string tenantId,
        Guid engagementId,
        Guid evidenceId,
        EvidenceDirection direction,
        CancellationToken cancellationToken = default) =>
        throw new EvidenceReadException(
            "The evidence pipeline is not configured for this deployment.");
}