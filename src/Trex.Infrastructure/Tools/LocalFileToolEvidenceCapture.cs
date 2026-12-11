using System.Text.Json;

using Trex.Application.Tools;

namespace Trex.Infrastructure.Tools;

public sealed record LocalEvidenceOptions
{
    public string? Directory { get; init; }
}

/// <summary>
/// Local filesystem evidence adapter for the local lab. Production evidence storage and
/// integrity controls remain M4 work; this adapter keeps lab evidence out of logs and makes
/// the execution path demonstrably non-in-memory.
/// </summary>
public sealed class LocalFileToolEvidenceCapture(LocalEvidenceOptions? options = null)
    : IToolEvidenceCapture
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _directory = options?.Directory
        ?? Path.Combine(Path.GetTempPath(), "trex-local-evidence");

    public async Task<ToolEvidenceCaptureResult> CaptureAsync(
        ToolExecutionEvidence evidence,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        Directory.CreateDirectory(_directory);
        var id = Guid.NewGuid().ToString("N");
        var path = Path.Combine(_directory, $"evidence-{id}.json");
        await File.WriteAllTextAsync(
            path,
            JsonSerializer.Serialize(evidence, JsonOptions),
            cancellationToken).ConfigureAwait(false);

        return new ToolEvidenceCaptureResult(
            $"local-file:{path}",
            Complete: true,
            Truncated: false,
            Redacted: false,
            "Local lab evidence captured without production redaction or encryption.");
    }
}