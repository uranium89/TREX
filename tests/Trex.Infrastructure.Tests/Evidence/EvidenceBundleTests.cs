using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Trex.Application.Evidence;
using Trex.Application.Findings;
using Trex.Application.Time;
using Trex.Domain.Evidence;
using Trex.Domain.Findings;

namespace Trex.Infrastructure.Tests.Evidence;

public sealed class EvidenceBundleTests
{
    private static readonly Guid EngagementId = Guid.Parse("12341234-1234-1234-1234-123412341234");
    private static readonly Guid EvidenceId = Guid.Parse("56785678-5678-5678-5678-567856785678");
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 20, 0, 0, TimeSpan.Zero);
    private static readonly string Sha = new('a', 64);
    private const string Vector =
        "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N";

    [Fact]
    public async Task A_valid_bundle_verifies_and_contains_findings_and_evidence()
    {
        var harness = new Harness();

        var bundle = await harness.Service.ExportAsync("tenant-a", EngagementId);
        var result = harness.Verifier.Verify(bundle.Zip);

        Assert.True(result.IsValid, string.Join(" | ", result.Errors));
        Assert.Equal(2, bundle.Manifest.Evidence.Count);
        Assert.Single(bundle.Manifest.Findings);
        Assert.Contains(
            $"evidence:{EvidenceId:D}:Response",
            bundle.Manifest.Findings[0].EvidenceReferences);
    }

    [Fact]
    public async Task Redacted_and_truncated_content_is_reported_as_a_limitation()
    {
        var harness = new Harness
        {
            ResponseStatus = EvidenceCaptureStatus.Redacted,
            RequestStatus = EvidenceCaptureStatus.Truncated
        };

        var bundle = await harness.Service.ExportAsync("tenant-a", EngagementId);
        var result = harness.Verifier.Verify(bundle.Zip);

        Assert.True(result.IsValid, string.Join(" | ", result.Errors));
        Assert.Contains(result.Warnings, warning => warning.Contains("redacted", StringComparison.Ordinal));
        Assert.Contains(result.Warnings, warning => warning.Contains("truncated", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Tampered_evidence_fails_hash_verification()
    {
        var harness = new Harness();
        var bundle = await harness.Service.ExportAsync("tenant-a", EngagementId);
        var tampered = RewriteZip(bundle.Zip, entries =>
            entries[$"evidence/{EvidenceId:D}-Response.txt"] = Encoding.UTF8.GetBytes("tampered"));

        var result = harness.Verifier.Verify(tampered);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("SHA-256", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_missing_evidence_entry_fails_verification()
    {
        var harness = new Harness();
        var bundle = await harness.Service.ExportAsync("tenant-a", EngagementId);
        var missing = RewriteZip(bundle.Zip, entries =>
            entries.Remove($"evidence/{EvidenceId:D}-Request.txt"));

        var result = harness.Verifier.Verify(missing);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("missing", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_tampered_manifest_fails_signature_verification()
    {
        var harness = new Harness();
        var bundle = await harness.Service.ExportAsync("tenant-a", EngagementId);
        var tampered = RewriteZip(bundle.Zip, entries =>
        {
            var manifest = JsonNode.Parse(entries["manifest.json"])!;
            manifest["limitations"] = new JsonArray("tampered");
            entries["manifest.json"] = Encoding.UTF8.GetBytes(manifest.ToJsonString());
        });

        var result = harness.Verifier.Verify(tampered);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("signature", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task An_unsupported_manifest_version_is_rejected()
    {
        var harness = new Harness();
        var bundle = await harness.Service.ExportAsync("tenant-a", EngagementId);
        var unsupported = RewriteZip(bundle.Zip, entries =>
        {
            var manifest = JsonNode.Parse(entries["manifest.json"])!;
            manifest["schemaVersion"] = 2;
            entries["manifest.json"] = Encoding.UTF8.GetBytes(manifest.ToJsonString());
        });

        var result = harness.Verifier.Verify(unsupported);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("schema version", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Verification_requires_the_matching_rotated_key()
    {
        var harness = new Harness();
        var bundle = await harness.Service.ExportAsync("tenant-a", EngagementId);
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        using var wrongVerifier = new EcdsaEvidenceBundleVerifier(
            new Dictionary<string, string>
            {
                [harness.KeyId] = otherKey.ExportSubjectPublicKeyInfoPem()
            });
        var result = new EvidenceBundleVerifier(wrongVerifier).Verify(bundle.Zip);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("signature", StringComparison.OrdinalIgnoreCase));
    }

    private static byte[] RewriteZip(byte[] original, Action<Dictionary<string, byte[]>> mutate)
    {
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using (var input = new MemoryStream(original, writable: false))
        using (var archive = new ZipArchive(input, ZipArchiveMode.Read))
        {
            foreach (var entry in archive.Entries)
            {
                using var stream = entry.Open();
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                entries[entry.FullName] = buffer.ToArray();
            }
        }

        mutate(entries);

        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, bytes) in entries)
            {
                var entry = archive.CreateEntry(path);
                using var stream = entry.Open();
                stream.Write(bytes);
            }
        }

        return output.ToArray();
    }

    private sealed class Harness
    {
        private readonly ECDsa _key;
        private readonly string _publicKeyPem;

        public Harness()
        {
            _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            KeyId = "test-key-v1";
            _publicKeyPem = _key.ExportSubjectPublicKeyInfoPem();

            var finding = Finding.Create(
                Guid.NewGuid(), "tenant-a", EngagementId, "Reflected input",
                "Reflected input summary", Vector, 9.1m, "CWE-79",
                "app.lab.example", 443, FindingSourceKind.AgentProposal,
                "worker-1", "creator", Now);
            finding.ReviewSeverity(Vector, 9.1m, "severity-reviewer", Now);
            finding.Verify(
                new FindingEvidenceProof(
                    EvidenceId, EvidenceDirection.Response, Sha, "response body", Now),
                "verifier",
                Now);

            var record = EvidenceRecord.Create(
                EvidenceId,
                "tenant-a",
                EngagementId,
                "worker-1",
                Guid.NewGuid(),
                "http.get",
                1,
                "http.get",
                "corr",
                "app.lab.example",
                443,
                EvidenceCaptureStatus.Complete,
                failureReason: null,
                EvidenceContentReference.Create(
                    "text/plain", new string('b', 64), 8, KeyId, EvidenceCaptureStatus.Complete),
                EvidenceContentReference.Create(
                    "text/plain", Sha, 13, KeyId, EvidenceCaptureStatus.Complete),
                null,
                Now);

            Service = new EvidenceBundleService(
                new FakeEvidenceRepository(record),
                new StubReader(this),
                new FakeFindingRepository(finding),
                new EcdsaEvidenceBundleSigner(new EvidenceSigningOptions
                {
                    KeyId = KeyId,
                    PrivateKeyPem = _key.ExportPkcs8PrivateKeyPem()
                }),
                new FixedClock());
            Verifier = new EvidenceBundleVerifier(
                new EcdsaEvidenceBundleVerifier(
                    new Dictionary<string, string> { [KeyId] = _publicKeyPem }));
        }

        public string KeyId { get; }

        public EvidenceCaptureStatus RequestStatus { get; init; } = EvidenceCaptureStatus.Complete;

        public EvidenceCaptureStatus ResponseStatus { get; init; } = EvidenceCaptureStatus.Complete;

        public EvidenceBundleService Service { get; }

        public EvidenceBundleVerifier Verifier { get; }

        private sealed class StubReader(Harness harness) : IEvidenceReader
        {
            public Task<EvidenceContent> ReadAsync(
                string tenantId,
                Guid engagementId,
                Guid evidenceId,
                EvidenceDirection direction,
                CancellationToken cancellationToken = default)
            {
                var body = direction == EvidenceDirection.Request ? "request" : "response body";
                var bytes = Encoding.UTF8.GetBytes(body);
                return Task.FromResult(new EvidenceContent(
                    evidenceId,
                    engagementId,
                    direction,
                    body,
                    Convert.ToHexStringLower(SHA256.HashData(bytes)),
                    bytes.Length,
                    direction == EvidenceDirection.Request
                        ? harness.RequestStatus
                        : harness.ResponseStatus));
            }
        }
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakeEvidenceRepository(EvidenceRecord record) : IEvidenceRepository
    {
        public Task AddAsync(EvidenceRecord evidence, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<EvidenceRecord?> FindAsync(
            string tenantId, Guid evidenceId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<EvidenceRecord?>(evidenceId == record.Id ? record : null);

        public Task<IReadOnlyList<EvidenceRecord>> ListForEngagementAsync(
            string tenantId, Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EvidenceRecord>>([record]);
    }

    private sealed class FakeFindingRepository(Finding finding) : IFindingRepository
    {
        public Task AddAsync(Finding item, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Finding?> FindAsync(
            string tenantId, Guid findingId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<Finding?>(findingId == finding.Id ? finding : null);

        public Task SaveAsync(
            Finding item, long expectedRevision,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task AddTransitionAsync(
            FindingTransition transition, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Finding>> ListForEngagementAsync(
            string tenantId, Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Finding>>([finding]);

        public Task<IReadOnlyList<FindingTransition>> ListTransitionsAsync(
            string tenantId, Guid findingId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FindingTransition>>([]);

        public Task AddRetestAsync(
            FindingRetest retest, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<FindingRetest>> ListRetestsAsync(
            string tenantId, Guid findingId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FindingRetest>>([]);
    }
}