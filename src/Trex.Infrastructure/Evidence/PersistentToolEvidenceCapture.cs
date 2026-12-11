using Trex.Application.Evidence;
using Trex.Application.Tools;

namespace Trex.Infrastructure.Evidence;

/// <summary>
/// Production evidence adapter: redacts, bounds, hashes, encrypts, and persists tool traffic.
/// The returned reference points at the immutable evidence record.
/// </summary>
public sealed class PersistentToolEvidenceCapture(EvidenceCaptureService capture)
    : IToolEvidenceCapture
{
    private readonly EvidenceCaptureService _capture =
        capture ?? throw new ArgumentNullException(nameof(capture));

    public async Task<ToolEvidenceCaptureResult> CaptureAsync(
        ToolExecutionEvidence evidence,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        var outcome = await _capture
            .CaptureAsync(
                new EvidenceCaptureInput(
                    evidence.TenantId,
                    evidence.EngagementId,
                    evidence.WorkerId,
                    evidence.ToolId,
                    evidence.ToolName,
                    evidence.ToolVersion,
                    evidence.ToolName,
                    evidence.CorrelationId,
                    evidence.TargetHost,
                    evidence.TargetPort,
                    evidence.RequestContent ?? "{}",
                    evidence.Output,
                    "application/json",
                    evidence.IsError),
                cancellationToken)
            .ConfigureAwait(false);

        return new ToolEvidenceCaptureResult(
            outcome.Reference,
            outcome.Complete,
            outcome.Truncated,
            outcome.Redacted,
            outcome.Summary);
    }
}