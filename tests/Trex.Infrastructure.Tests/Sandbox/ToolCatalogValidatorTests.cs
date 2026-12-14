using System.Security.Cryptography;
using System.Text;

using Trex.Application.Sandbox;

namespace Trex.Infrastructure.Tests.Sandbox;

public sealed class ToolCatalogValidatorTests
{
    private const string SbomContent =
        """{"bomFormat":"CycloneDX","specVersion":"1.5","components":[{"type":"library","name":"busybox"}]}""";

    private const string ScanContent =
        """{"scanner":"trivy","version":"0.58.0","summary":{"critical":0,"high":0,"medium":1}}""";

    private const string Digest =
        "sha256:73aaf090f3d85aa34ee199857f03fa3a95c8ede2ffd4cc2cdb5b94e566b11662";

    [Fact]
    public void An_empty_catalog_is_valid()
    {
        var result = WithCatalog(
            """{"schemaVersion":1,"images":[]}""",
            (_, _) => { });

        Assert.True(result.IsValid, string.Join(" | ", result.Errors));
    }

    [Fact]
    public void A_pinned_image_with_matching_evidence_passes()
    {
        var result = WithCatalog(ValidCatalog(), WriteEvidence);

        Assert.True(result.IsValid, string.Join(" | ", result.Errors));
    }

    [Fact]
    public void A_mutable_tag_is_rejected()
    {
        var result = WithCatalog(
            ValidCatalog(reference: "busybox:latest"),
            WriteEvidence);

        Assert.Contains(result.Errors, error => error.Contains("pinned", StringComparison.Ordinal));
    }

    [Fact]
    public void Missing_evidence_is_rejected()
    {
        var result = WithCatalog(
            ValidCatalog(),
            (directory, _) =>
            {
                File.WriteAllText(Path.Combine(directory, "scan.json"), ScanContent);
            });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("SBOM file does not exist", StringComparison.Ordinal));
    }

    [Fact]
    public void A_hash_mismatch_is_rejected()
    {
        var result = WithCatalog(
            ValidCatalog(sbomHash: new string('0', 64)),
            WriteEvidence);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("SBOM SHA-256 does not match", StringComparison.Ordinal));
    }

    [Fact]
    public void Critical_or_high_findings_block_the_image()
    {
        var result = WithCatalog(
            ValidCatalog(critical: 1, high: 2),
            (directory, _) =>
            {
                File.WriteAllText(Path.Combine(directory, "sbom.json"), SbomContent);
                File.WriteAllText(
                    Path.Combine(directory, "scan.json"),
                    """{"scanner":"trivy","summary":{"critical":1,"high":2}}""");
            });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("vulnerability gate", StringComparison.Ordinal));
    }

    [Fact]
    public void Catalog_and_scan_report_counts_must_agree()
    {
        const string changedScan = """{"scanner":"trivy","summary":{"critical":1,"high":0}}""";
        var result = WithCatalog(
            ValidCatalog(critical: 0, high: 0, scanHash: Hash(changedScan)),
            (directory, _) =>
            {
                File.WriteAllText(Path.Combine(directory, "sbom.json"), SbomContent);
                File.WriteAllText(Path.Combine(directory, "scan.json"), changedScan);
            });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("do not match", StringComparison.Ordinal));
    }

    [Fact]
    public void A_missing_human_review_is_rejected()
    {
        var result = WithCatalog(
            ValidCatalog(approvedBy: string.Empty),
            WriteEvidence);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("human review", StringComparison.Ordinal));
    }

    [Fact]
    public void Evidence_paths_cannot_escape_the_catalog_directory()
    {
        var result = WithCatalog(
            ValidCatalog(sbomPath: "../../etc/passwd"),
            WriteEvidence);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("escapes", StringComparison.Ordinal));
    }

    [Fact]
    public void An_sbom_without_components_is_rejected()
    {
        const string emptySbom = """{"bomFormat":"CycloneDX","components":[]}""";
        var result = WithCatalog(
            ValidCatalog(sbomHash: Hash(emptySbom)),
            (directory, _) =>
            {
                File.WriteAllText(Path.Combine(directory, "sbom.json"), emptySbom);
                File.WriteAllText(Path.Combine(directory, "scan.json"), ScanContent);
            });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("no components", StringComparison.Ordinal));
    }

    [Fact]
    public void Duplicate_digests_are_rejected()
    {
        var single = ValidCatalog();
        var document = single.Replace(
            "\"images\": [",
            "\"images\": [" + EntryJson() + ",",
            StringComparison.Ordinal);

        var result = WithCatalog(document, WriteEvidence);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("duplicates digest", StringComparison.Ordinal));
    }

    [Fact]
    public void The_committed_catalog_is_valid()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null
            && !File.Exists(Path.Combine(directory.FullName, "Trex.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var catalog = Path.Combine(directory.FullName, "deploy", "tools", "catalog.json");
        var result = ToolCatalogValidator.Validate(catalog);

        Assert.True(result.IsValid, string.Join(" | ", result.Errors));
    }

    private static ToolCatalogValidationResult WithCatalog(
        string catalog,
        Action<string, string> writeEvidence)
    {
        var directory = Directory.CreateTempSubdirectory("trex-tool-catalog-").FullName;
        try
        {
            writeEvidence(directory, catalog);
            var path = Path.Combine(directory, "catalog.json");
            File.WriteAllText(path, catalog);
            return ToolCatalogValidator.Validate(path);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort cleanup of a temp fixture.
            }
        }
    }

    private static void WriteEvidence(string directory, string catalog)
    {
        _ = catalog;
        File.WriteAllText(Path.Combine(directory, "sbom.json"), SbomContent);
        File.WriteAllText(Path.Combine(directory, "scan.json"), ScanContent);
    }

    private static string ValidCatalog(
        string reference = "busybox@" + Digest,
        string sbomPath = "sbom.json",
        string sbomHash = "",
        int critical = 0,
        int high = 0,
        string approvedBy = "security-reviewer",
        string? scanHash = null)
    {
        if (string.IsNullOrEmpty(sbomHash))
        {
            sbomHash = Hash(SbomContent);
        }

        return $$"""
        {
          "schemaVersion": 1,
          "images": [
            {
              "name": "busybox",
              "reference": "{{reference}}",
              "purpose": "Pinned fixture helper.",
              "sbom": { "path": "{{sbomPath}}", "sha256": "{{sbomHash}}" },
              "scan": {
                "path": "scan.json",
                "sha256": "{{scanHash ?? Hash(ScanContent)}}",
                "critical": {{critical}},
                "high": {{high}},
                "scannedAtUtc": "2026-12-11T00:00:00Z"
              },
              "review": {
                "approvedBy": "{{approvedBy}}",
                "approvedAtUtc": "2026-12-11T00:00:00Z",
                "changeReference": "PR-1"
              }
            }
          ]
        }
        """;
    }

    private static string EntryJson() => $$"""
        {
          "name": "duplicate",
          "reference": "busybox@{{Digest}}",
          "purpose": "Duplicate fixture.",
          "sbom": { "path": "sbom.json", "sha256": "{{Hash(SbomContent)}}" },
          "scan": {
            "path": "scan.json",
            "sha256": "{{Hash(ScanContent)}}",
            "critical": 0,
            "high": 0,
            "scannedAtUtc": "2026-12-11T00:00:00Z"
          },
          "review": {
            "approvedBy": "security-reviewer",
            "approvedAtUtc": "2026-12-11T00:00:00Z",
            "changeReference": "PR-1"
          }
        }
        """;

    private static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}