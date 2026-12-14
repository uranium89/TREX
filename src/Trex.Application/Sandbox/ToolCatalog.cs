using System.Security.Cryptography;
using System.Text.Json;

namespace Trex.Application.Sandbox;

/// <summary>A reviewed assessment tool image and its provenance evidence.</summary>
public sealed record ToolCatalogDocument(
    int SchemaVersion,
    IReadOnlyList<ToolCatalogEntry> Images);

public sealed record ToolCatalogEntry(
    string Name,
    string Reference,
    string Purpose,
    ToolCatalogEvidence Sbom,
    ToolCatalogScan Scan,
    ToolCatalogReview Review);

public sealed record ToolCatalogEvidence(string Path, string Sha256);

public sealed record ToolCatalogScan(
    string Path,
    string Sha256,
    int Critical,
    int High,
    DateTimeOffset ScannedAtUtc);

public sealed record ToolCatalogReview(
    string ApprovedBy,
    DateTimeOffset ApprovedAtUtc,
    string ChangeReference);

public sealed record ToolCatalogValidationResult(
    bool IsValid,
    IReadOnlyList<string> Errors)
{
    public static ToolCatalogValidationResult Success() => new(true, []);

    public static ToolCatalogValidationResult Failure(IEnumerable<string> errors) =>
        new(false, errors.ToArray());
}

/// <summary>
/// Validates the checked-in tool catalog before CI or a release can use an image. An image
/// must be digest-pinned, have matching SBOM and vulnerability-scan evidence, pass the
/// critical/high gate, and carry a human review reference. Paths are resolved under the
/// catalog directory so evidence cannot escape the repository tree.
/// </summary>
public static class ToolCatalogValidator
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public static ToolCatalogValidationResult Validate(string catalogPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogPath, nameof(catalogPath));

        var fullPath = Path.GetFullPath(catalogPath);
        if (!File.Exists(fullPath))
        {
            return ToolCatalogValidationResult.Failure([$"Catalog '{catalogPath}' does not exist."]);
        }

        ToolCatalogDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<ToolCatalogDocument>(
                File.ReadAllText(fullPath),
                JsonOptions);
        }
        catch (JsonException exception)
        {
            return ToolCatalogValidationResult.Failure(
                [$"Catalog is not valid JSON: {exception.Message}"]);
        }

        if (document is null)
        {
            return ToolCatalogValidationResult.Failure(["Catalog is empty."]);
        }

        var errors = new List<string>();
        if (document.SchemaVersion != 1)
        {
            errors.Add($"Unsupported catalog schema version {document.SchemaVersion}.");
        }

        if (document.Images is null)
        {
            errors.Add("The catalog must contain an images array.");
            return ToolCatalogValidationResult.Failure(errors);
        }

        var directory = Path.GetDirectoryName(fullPath) ?? ".";
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var references = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in document.Images)
        {
            ValidateEntry(entry, directory, names, references, errors);
        }

        return errors.Count == 0
            ? ToolCatalogValidationResult.Success()
            : ToolCatalogValidationResult.Failure(errors);
    }

    /// <summary>
    /// Resolves the digest-pinned image for a tool. The catalog must validate first; matching
    /// is exact tool name, then an explicit override, then the longest catalog name that is a
    /// dot-prefixed namespace of the tool name (for example image <c>web</c> for
    /// <c>web.http_inspect</c>). Anything else fails closed.
    /// </summary>
    public static SandboxImage ResolveImage(
        string catalogPath,
        string toolName,
        IReadOnlyDictionary<string, string>? overrides = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogPath, nameof(catalogPath));
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName, nameof(toolName));

        var validation = Validate(catalogPath);
        if (!validation.IsValid)
        {
            throw new SandboxException(
                $"The tool catalog is invalid: {string.Join(" | ", validation.Errors)}");
        }

        ToolCatalogDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<ToolCatalogDocument>(
                File.ReadAllText(catalogPath),
                JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new SandboxException("The tool catalog is not valid JSON.", exception);
        }

        var entries = document?.Images;
        if (entries is null || entries.Count == 0)
        {
            throw new SandboxException("The tool catalog contains no pinned images.");
        }

        ToolCatalogEntry? entry = null;
        if (overrides is not null
            && overrides.TryGetValue(toolName, out var mappedName)
            && !string.IsNullOrWhiteSpace(mappedName))
        {
            entry = entries.FirstOrDefault(
                item => string.Equals(item.Name, mappedName.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        entry ??= entries.FirstOrDefault(
            item => string.Equals(item.Name, toolName, StringComparison.OrdinalIgnoreCase));

        entry ??= entries
            .Where(item => toolName.StartsWith(item.Name + ".", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.Name.Length)
            .FirstOrDefault();

        if (entry is null)
        {
            throw new SandboxException(
                $"No pinned sandbox image is registered for tool '{toolName}'.");
        }

        return SandboxImage.Parse(entry.Reference);
    }

    private static void ValidateEntry(
        ToolCatalogEntry entry,
        string directory,
        HashSet<string> names,
        HashSet<string> references,
        List<string> errors)
    {
        var label = string.IsNullOrWhiteSpace(entry.Name) ? "<unnamed>" : entry.Name.Trim();
        if (string.IsNullOrWhiteSpace(entry.Name))
        {
            errors.Add("An image entry has no name.");
        }
        else if (!names.Add(entry.Name.Trim()))
        {
            errors.Add($"Image name '{label}' is duplicated.");
        }

        if (!TryValidateReference(entry.Reference, out var reference))
        {
            errors.Add($"Image '{label}' must be pinned as repository@sha256:<64 hex>.");
        }
        else if (!references.Add(reference))
        {
            errors.Add($"Image '{label}' duplicates digest {reference}.");
        }

        if (string.IsNullOrWhiteSpace(entry.Purpose))
        {
            errors.Add($"Image '{label}' has no documented purpose.");
        }

        if (string.IsNullOrWhiteSpace(entry.Review?.ApprovedBy)
            || string.IsNullOrWhiteSpace(entry.Review.ChangeReference))
        {
            errors.Add($"Image '{label}' is missing a human review approval.");
        }

        ValidateEvidence(
            label,
            "SBOM",
            entry.Sbom,
            directory,
            errors,
            content => ValidateSbom(content, label, errors));

        ValidateEvidence(
            label,
            "scan report",
            entry.Scan is null
                ? null
                : new ToolCatalogEvidence(entry.Scan.Path, entry.Scan.Sha256),
            directory,
            errors,
            content => ValidateScan(content, entry.Scan!, label, errors));

        if (entry.Scan is not null)
        {
            if (entry.Scan.Critical != 0 || entry.Scan.High != 0)
            {
                errors.Add(
                    $"Image '{label}' fails the vulnerability gate (critical={entry.Scan.Critical}, high={entry.Scan.High}).");
            }

            if (entry.Scan.ScannedAtUtc == default)
            {
                errors.Add($"Image '{label}' has no scan timestamp.");
            }
        }
    }

    private static void ValidateEvidence(
        string label,
        string kind,
        ToolCatalogEvidence? evidence,
        string directory,
        List<string> errors,
        Action<string> validateContent)
    {
        if (evidence is null || string.IsNullOrWhiteSpace(evidence.Path))
        {
            errors.Add($"Image '{label}' has no {kind} path.");
            return;
        }

        if (string.IsNullOrWhiteSpace(evidence.Sha256)
            || evidence.Sha256.Length != 64
            || !evidence.Sha256.All(char.IsAsciiHexDigit))
        {
            errors.Add($"Image '{label}' has an invalid {kind} SHA-256.");
            return;
        }

        var path = ResolveEvidencePath(directory, evidence.Path);
        if (path is null)
        {
            errors.Add($"Image '{label}' {kind} path escapes the catalog directory.");
            return;
        }

        if (!File.Exists(path))
        {
            errors.Add($"Image '{label}' {kind} file does not exist: {evidence.Path}.");
            return;
        }

        var content = File.ReadAllBytes(path);
        var actual = Convert.ToHexStringLower(SHA256.HashData(content));
        if (!string.Equals(actual, evidence.Sha256.ToLowerInvariant(), StringComparison.Ordinal))
        {
            errors.Add($"Image '{label}' {kind} SHA-256 does not match the catalog.");
            return;
        }

        validateContent(System.Text.Encoding.UTF8.GetString(content));
    }

    private static void ValidateSbom(string content, string label, List<string> errors)
    {
        try
        {
            using var document = JsonDocument.Parse(content);
            if (!document.RootElement.TryGetProperty("bomFormat", out var format)
                || !string.Equals(format.GetString(), "CycloneDX", StringComparison.Ordinal))
            {
                errors.Add($"Image '{label}' SBOM is not CycloneDX.");
            }

            if (!document.RootElement.TryGetProperty("components", out var components)
                || components.ValueKind != JsonValueKind.Array
                || components.GetArrayLength() == 0)
            {
                errors.Add($"Image '{label}' SBOM has no components.");
            }
        }
        catch (JsonException)
        {
            errors.Add($"Image '{label}' SBOM is not valid JSON.");
        }
    }

    private static void ValidateScan(string content, ToolCatalogScan scan, string label, List<string> errors)
    {
        try
        {
            using var document = JsonDocument.Parse(content);
            if (!document.RootElement.TryGetProperty("scanner", out var scanner)
                || string.IsNullOrWhiteSpace(scanner.GetString()))
            {
                errors.Add($"Image '{label}' scan report has no scanner identity.");
            }

            if (!document.RootElement.TryGetProperty("summary", out var summary)
                || summary.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"Image '{label}' scan report has no summary.");
                return;
            }

            var critical = ReadInt(summary, "critical");
            var high = ReadInt(summary, "high");
            if (critical != scan.Critical || high != scan.High)
            {
                errors.Add($"Image '{label}' scan counts do not match the scan report.");
            }
        }
        catch (JsonException)
        {
            errors.Add($"Image '{label}' scan report is not valid JSON.");
        }
    }

    private static int ReadInt(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.TryGetInt32(out var number)
            ? number
            : -1;

    private static bool TryValidateReference(string? reference, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(reference))
        {
            return false;
        }

        try
        {
            var image = SandboxImage.Parse(reference);
            normalized = image.Reference;
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string? ResolveEvidencePath(string directory, string relativePath)
    {
        if (Path.IsPathRooted(relativePath))
        {
            return null;
        }

        var root = Path.GetFullPath(directory);
        var candidate = Path.GetFullPath(Path.Combine(root, relativePath));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        return candidate.StartsWith(prefix, StringComparison.Ordinal) ? candidate : null;
    }
}