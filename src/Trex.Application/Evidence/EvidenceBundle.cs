using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Findings;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Domain.Evidence;
using Trex.Domain.Findings;

namespace Trex.Application.Evidence;

public sealed record BundleEvidenceItem(
    Guid EvidenceId,
    EvidenceDirection Direction,
    string ContentType,
    string Sha256,
    long Length,
    EvidenceCaptureStatus Status,
    string FilePath);

public sealed record BundleFindingItem(
    Guid FindingId,
    string Title,
    string Summary,
    string OriginalClaim,
    FindingStatus Status,
    decimal CvssScore,
    string? CweId,
    string AffectedHost,
    int AffectedPort,
    IReadOnlyList<string> EvidenceReferences);

public sealed record EvidenceBundleManifest(
    int SchemaVersion,
    Guid BundleId,
    DateTimeOffset CreatedAtUtc,
    string TenantId,
    Guid EngagementId,
    IReadOnlyList<BundleEvidenceItem> Evidence,
    IReadOnlyList<BundleFindingItem> Findings,
    string KeyId,
    string Algorithm,
    IReadOnlyList<string> Limitations);

public sealed record EvidenceBundleSignature(
    string KeyId,
    string Algorithm,
    string SignatureBase64);

public sealed record EvidenceBundleResult(
    byte[] Zip,
    EvidenceBundleManifest Manifest);

public sealed record EvidenceBundleVerificationResult(
    bool IsValid,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings)
{
    public static EvidenceBundleVerificationResult Success(IReadOnlyList<string> warnings) =>
        new(true, [], warnings);

    public static EvidenceBundleVerificationResult Failure(
        IReadOnlyList<string> errors,
        IReadOnlyList<string> warnings) =>
        new(false, errors, warnings);
}

/// <summary>Signs bundle manifests with a managed key; never expose private material.</summary>
public interface IEvidenceBundleSigner
{
    string KeyId { get; }

    string Algorithm { get; }

    byte[] Sign(ReadOnlySpan<byte> data);
}

/// <summary>Verifies a detached manifest signature for a configured public key.</summary>
public interface IEvidenceBundleSignatureVerifier
{
    bool Verify(string keyId, string algorithm, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature);
}

public sealed class EvidenceBundleException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// Builds a portable ZIP containing a versioned manifest, redacted evidence bodies, finding
/// references, capture metadata, and a detached signature over the exact manifest bytes.
/// </summary>
public sealed class EvidenceBundleService
{
    public const int SchemaVersion = 1;
    public const string ManifestEntry = "manifest.json";
    public const string SignatureEntry = "signature.json";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false
    };

    private readonly IEvidenceRepository _evidence;
    private readonly IEvidenceReader _reader;
    private readonly IFindingRepository _findings;
    private readonly IEvidenceBundleSigner _signer;
    private readonly IClock _clock;
    private readonly ITenantContext? _tenant;

    public EvidenceBundleService(
        IEvidenceRepository evidence,
        IEvidenceReader reader,
        IFindingRepository findings,
        IEvidenceBundleSigner signer,
        IClock clock,
        ITenantContext? tenant = null)
    {
        _evidence = evidence ?? throw new ArgumentNullException(nameof(evidence));
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _findings = findings ?? throw new ArgumentNullException(nameof(findings));
        _signer = signer ?? throw new ArgumentNullException(nameof(signer));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _tenant = tenant;
    }

    public async Task<EvidenceBundleResult> ExportAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        TenantGuard.Ensure(_tenant, tenantId);

        var findings = await _findings
            .ListForEngagementAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
        var records = await _evidence
            .ListForEngagementAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);

        var evidenceItems = new List<BundleEvidenceItem>();
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var limitations = new List<string>();
        foreach (var record in records)
        {
            if (record.Status == EvidenceCaptureStatus.Failed)
            {
                limitations.Add(
                    $"Evidence {record.Id:D} failed capture and has no exported body.");
                continue;
            }

            foreach (var direction in new[] { EvidenceDirection.Request, EvidenceDirection.Response })
            {
                var reference = direction == EvidenceDirection.Request
                    ? record.Request
                    : record.Response;
                if (reference is null)
                {
                    limitations.Add($"Evidence {record.Id:D} has no {direction} body.");
                    continue;
                }

                var content = await ReadOrNullAsync(
                    tenantId, engagementId, record.Id, direction, limitations, cancellationToken)
                    .ConfigureAwait(false);
                if (content is null)
                {
                    continue;
                }

                var path = $"evidence/{record.Id:D}-{direction}.txt";
                files[path] = Encoding.UTF8.GetBytes(content.Content);
                evidenceItems.Add(new BundleEvidenceItem(
                    record.Id,
                    direction,
                    reference.ContentType,
                    content.Sha256,
                    content.Length,
                    content.Status,
                    path));

                if (content.Status == EvidenceCaptureStatus.Truncated)
                {
                    limitations.Add($"Evidence {record.Id:D} {direction} was truncated at capture.");
                }
                else if (content.Status == EvidenceCaptureStatus.Redacted)
                {
                    limitations.Add($"Evidence {record.Id:D} {direction} was redacted at capture.");
                }
            }
        }

        var findingItems = findings
            .Select(finding => new BundleFindingItem(
                finding.Id,
                finding.Title,
                finding.Summary,
                finding.OriginalClaim,
                finding.Status,
                finding.CvssScore,
                finding.CweId,
                finding.AffectedHost,
                finding.AffectedPort,
                finding.Evidence
                    .Select(reference => $"evidence:{reference.EvidenceId:D}:{reference.Direction}")
                    .ToArray()))
            .ToArray();

        var manifest = new EvidenceBundleManifest(
            SchemaVersion,
            Guid.NewGuid(),
            _clock.UtcNow,
            tenantId,
            engagementId,
            evidenceItems,
            findingItems,
            _signer.KeyId,
            _signer.Algorithm,
            limitations.Distinct(StringComparer.Ordinal).ToArray());

        var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, JsonOptions);
        var signature = _signer.Sign(manifestBytes);
        var signatureBytes = JsonSerializer.SerializeToUtf8Bytes(
            new EvidenceBundleSignature(
                _signer.KeyId,
                _signer.Algorithm,
                Convert.ToBase64String(signature)),
            JsonOptions);

        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, ManifestEntry, manifestBytes);
            WriteEntry(archive, SignatureEntry, signatureBytes);
            foreach (var (path, bytes) in files.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                WriteEntry(archive, path, bytes);
            }
        }

        return new EvidenceBundleResult(output.ToArray(), manifest);
    }

    /// <summary>
    /// Reads one evidence body, recording an unreadable item as a limitation instead of
    /// aborting the whole bundle export.
    /// </summary>
    private async Task<EvidenceContent?> ReadOrNullAsync(
        string tenantId,
        Guid engagementId,
        Guid evidenceId,
        EvidenceDirection direction,
        List<string> limitations,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _reader
                .ReadAsync(tenantId, engagementId, evidenceId, direction, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (EvidenceReadException exception)
        {
            limitations.Add(
                $"Evidence {evidenceId:D} {direction} could not be read: {exception.Message}");
            return null;
        }
    }

    private static void WriteEntry(ZipArchive archive, string path, byte[] bytes)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(bytes);
    }
}

/// <summary>
/// Offline bundle verifier. It validates the manifest schema, detached signature, entry
/// hashes, finding references, and reports missing/tampered entries plus redacted or
/// truncated content as limitations.
/// </summary>
public sealed class EvidenceBundleVerifier(IEvidenceBundleSignatureVerifier verifier)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true
    };

    public EvidenceBundleVerificationResult Verify(byte[] zipBytes)
    {
        ArgumentNullException.ThrowIfNull(zipBytes);

        var errors = new List<string>();
        var warnings = new List<string>();
        try
        {
            using var stream = new MemoryStream(zipBytes, writable: false);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            var entries = ReadEntries(archive, errors);
            if (errors.Count > 0)
            {
                return EvidenceBundleVerificationResult.Failure(errors, warnings);
            }

            if (!entries.TryGetValue(EvidenceBundleService.ManifestEntry, out var manifestBytes))
            {
                return EvidenceBundleVerificationResult.Failure(
                    ["Bundle is missing manifest.json."], warnings);
            }

            EvidenceBundleManifest? manifest;
            try
            {
                manifest = JsonSerializer.Deserialize<EvidenceBundleManifest>(
                    manifestBytes, JsonOptions);
            }
            catch (JsonException)
            {
                return EvidenceBundleVerificationResult.Failure(
                    ["manifest.json is not valid JSON."], warnings);
            }

            if (manifest is null)
            {
                return EvidenceBundleVerificationResult.Failure(
                    ["manifest.json is empty."], warnings);
            }

            if (manifest.SchemaVersion != EvidenceBundleService.SchemaVersion)
            {
                return EvidenceBundleVerificationResult.Failure(
                    [$"Unsupported manifest schema version {manifest.SchemaVersion}."], warnings);
            }

            if (!VerifySignature(entries, manifest, errors))
            {
                return EvidenceBundleVerificationResult.Failure(errors, warnings);
            }

            VerifyEvidence(manifest, entries, errors, warnings);
            VerifyFindings(manifest, errors);

            return errors.Count == 0
                ? EvidenceBundleVerificationResult.Success(warnings)
                : EvidenceBundleVerificationResult.Failure(errors, warnings);
        }
        catch (InvalidDataException)
        {
            return EvidenceBundleVerificationResult.Failure(
                ["The bundle is not a valid ZIP archive."], warnings);
        }
    }

    private bool VerifySignature(
        Dictionary<string, byte[]> entries,
        EvidenceBundleManifest manifest,
        List<string> errors)
    {
        if (!entries.TryGetValue(EvidenceBundleService.SignatureEntry, out var signatureBytes))
        {
            errors.Add("Bundle is missing signature.json.");
            return false;
        }

        EvidenceBundleSignature? signature;
        try
        {
            signature = JsonSerializer.Deserialize<EvidenceBundleSignature>(
                signatureBytes, JsonOptions);
        }
        catch (JsonException)
        {
            errors.Add("signature.json is not valid JSON.");
            return false;
        }

        if (signature is null
            || string.IsNullOrWhiteSpace(signature.KeyId)
            || string.IsNullOrWhiteSpace(signature.Algorithm)
            || string.IsNullOrWhiteSpace(signature.SignatureBase64))
        {
            errors.Add("signature.json is incomplete.");
            return false;
        }

        if (!string.Equals(signature.KeyId, manifest.KeyId, StringComparison.Ordinal)
            || !string.Equals(signature.Algorithm, manifest.Algorithm, StringComparison.Ordinal))
        {
            errors.Add("The signature key/algorithm does not match the manifest.");
            return false;
        }

        byte[] signatureValue;
        try
        {
            signatureValue = Convert.FromBase64String(signature.SignatureBase64);
        }
        catch (FormatException)
        {
            errors.Add("The signature is not valid base64.");
            return false;
        }

        var verified = verifier.Verify(
            signature.KeyId,
            signature.Algorithm,
            entries[EvidenceBundleService.ManifestEntry],
            signatureValue);
        if (!verified)
        {
            errors.Add("The bundle signature could not be verified with the configured key.");
            return false;
        }

        return true;
    }

    private static void VerifyEvidence(
        EvidenceBundleManifest manifest,
        Dictionary<string, byte[]> entries,
        List<string> errors,
        List<string> warnings)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in manifest.Evidence)
        {
            if (!IsSafeEntryPath(item.FilePath))
            {
                errors.Add($"Evidence entry '{item.FilePath}' is not a safe relative path.");
                continue;
            }

            if (!seen.Add(item.FilePath))
            {
                errors.Add($"Evidence entry '{item.FilePath}' is duplicated.");
                continue;
            }

            if (!entries.TryGetValue(item.FilePath, out var bytes))
            {
                errors.Add($"Evidence entry '{item.FilePath}' is missing.");
                continue;
            }

            var actual = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (!string.Equals(actual, item.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"Evidence entry '{item.FilePath}' failed its SHA-256 check.");
            }

            if (item.Status == EvidenceCaptureStatus.Redacted)
            {
                warnings.Add($"Evidence {item.EvidenceId:D} {item.Direction} is redacted.");
            }
            else if (item.Status == EvidenceCaptureStatus.Truncated)
            {
                warnings.Add($"Evidence {item.EvidenceId:D} {item.Direction} is truncated.");
            }
        }

        foreach (var entry in entries.Keys.Where(path => path.StartsWith("evidence/", StringComparison.Ordinal)))
        {
            if (!seen.Contains(entry))
            {
                errors.Add($"Unexpected evidence entry '{entry}' is not listed in the manifest.");
            }
        }
    }

    private static void VerifyFindings(EvidenceBundleManifest manifest, List<string> errors)
    {
        var references = manifest.Evidence
            .Select(item => $"evidence:{item.EvidenceId:D}:{item.Direction}")
            .ToHashSet(StringComparer.Ordinal);
        foreach (var finding in manifest.Findings)
        {
            foreach (var reference in finding.EvidenceReferences)
            {
                if (!references.Contains(reference))
                {
                    errors.Add(
                        $"Finding {finding.FindingId:D} references missing evidence '{reference}'.");
                }
            }
        }
    }

    private static Dictionary<string, byte[]> ReadEntries(ZipArchive archive, List<string> errors)
    {
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            if (!IsSafeEntryPath(entry.FullName))
            {
                errors.Add($"Bundle entry '{entry.FullName}' is not a safe relative path.");
                continue;
            }

            if (!entries.TryAdd(entry.FullName, ReadEntry(entry)))
            {
                errors.Add($"Bundle entry '{entry.FullName}' is duplicated.");
            }
        }

        return entries;
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static bool IsSafeEntryPath(string path) =>
        !string.IsNullOrWhiteSpace(path)
        && !Path.IsPathRooted(path)
        && !path.Contains("..", StringComparison.Ordinal)
        && !path.Contains('\\', StringComparison.Ordinal)
        && !path.Contains(':', StringComparison.Ordinal);
}