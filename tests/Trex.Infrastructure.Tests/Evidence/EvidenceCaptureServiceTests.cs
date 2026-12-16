using System.Security.Cryptography;
using System.Text;

using Trex.Application.Evidence;
using Trex.Application.Time;
using Trex.Domain.Evidence;
using Trex.Infrastructure.Evidence;

namespace Trex.Infrastructure.Tests.Evidence;

public sealed class EvidenceCaptureServiceTests
{
    private static readonly Guid EngagementId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid ToolId = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Redacts_encrypts_and_links_content_to_the_action()
    {
        var harness = CreateHarness();
        var input = Input(
            request: """{"password":"super-secret","target":"app.lab"}""",
            response: "Authorization: Bearer abcdefghijklmnopqrstuvwxyz");

        var outcome = await harness.Service.CaptureAsync(input);

        Assert.Equal(EvidenceCaptureStatus.Redacted, outcome.Status);
        Assert.False(outcome.Complete);
        Assert.True(outcome.Redacted);
        Assert.False(outcome.Truncated);

        var record = await harness.Repository.FindAsync("tenant-a", outcome.EvidenceId);
        Assert.NotNull(record);
        Assert.Equal(EngagementId, record.EngagementId);
        Assert.Equal("worker-7", record.WorkerId);
        Assert.Equal(ToolId, record.ToolId);
        Assert.Equal("http.get", record.ActionName);
        Assert.Equal("app.lab.example", record.TargetHost);
        Assert.Equal(443, record.TargetPort);
        Assert.Equal("corr-1", record.CorrelationId);
        Assert.Equal(EvidenceCaptureStatus.Redacted, record.Status);

        var requestBlob = await harness.Blobs.FindAsync("tenant-a", record.Request!.Sha256);
        Assert.NotNull(requestBlob);
        var plaintext = harness.Protector.Unprotect(
            requestBlob.Ciphertext,
            requestBlob.KeyId,
            Aad("tenant-a", record.Request.Sha256));
        var text = Encoding.UTF8.GetString(plaintext);

        Assert.DoesNotContain("super-secret", text, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", text, StringComparison.Ordinal);
        Assert.Equal(
            record.Request.Sha256,
            Convert.ToHexStringLower(SHA256.HashData(plaintext)));
    }

    [Fact]
    public async Task Personal_data_is_redacted_before_encryption()
    {
        var harness = CreateHarness();
        var input = Input(
            """{"email":"user@example.com","ssn":"123-45-6789","card":"4111111111111111"}""",
            "contact user@example.com or 123-45-6789");

        var outcome = await harness.Service.CaptureAsync(input);

        Assert.Equal(EvidenceCaptureStatus.Redacted, outcome.Status);
        var record = await harness.Repository.FindAsync("tenant-a", outcome.EvidenceId);
        var request = Decrypt(harness, record!, EvidenceDirection.Request);
        var response = Decrypt(harness, record!, EvidenceDirection.Response);

        Assert.DoesNotContain("user@example.com", request, StringComparison.Ordinal);
        Assert.DoesNotContain("123-45-6789", request, StringComparison.Ordinal);
        Assert.DoesNotContain("4111111111111111", request, StringComparison.Ordinal);
        Assert.DoesNotContain("user@example.com", response, StringComparison.Ordinal);
        Assert.DoesNotContain("123-45-6789", response, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", request, StringComparison.Ordinal);
    }

    [Fact]
    public void An_allowlisted_false_positive_is_preserved()
    {
        var redactor = new RedactingEvidenceRedactor(new EvidenceRedactionOptions
        {
            AllowlistedValues = ["user@example.com"]
        });

        var result = redactor.Redact(
            """{"email":"user@example.com","token":"secret-value"}""",
            "application/json");

        Assert.Contains("user@example.com", result.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-value", result.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Oversized_content_is_truncated_and_marked_partial()
    {
        var harness = CreateHarness(maxContentBytes: 1024);
        var input = Input(new string('a', 5000), new string('b', 5000));

        var outcome = await harness.Service.CaptureAsync(input);

        Assert.Equal(EvidenceCaptureStatus.Truncated, outcome.Status);
        Assert.True(outcome.Truncated);
        Assert.False(outcome.Complete);

        var record = await harness.Repository.FindAsync("tenant-a", outcome.EvidenceId);
        var blob = await harness.Blobs.FindAsync("tenant-a", record!.Request!.Sha256);
        var plaintext = harness.Protector.Unprotect(
            blob!.Ciphertext,
            blob.KeyId,
            Aad("tenant-a", record.Request.Sha256));

        Assert.Contains("[TRUNCATED]", Encoding.UTF8.GetString(plaintext), StringComparison.Ordinal);
        Assert.True(plaintext.Length < 5000);
    }

    [Fact]
    public async Task Ciphertext_tampering_fails_integrity_verification()
    {
        var harness = CreateHarness();
        var outcome = await harness.Service.CaptureAsync(Input("{}", "ok"));
        var record = await harness.Repository.FindAsync("tenant-a", outcome.EvidenceId);
        var blob = await harness.Blobs.FindAsync("tenant-a", record!.Response!.Sha256);

        blob!.Ciphertext[^1] ^= 0xff;

        Assert.Throws<InvalidOperationException>(() => harness.Protector.Unprotect(
            blob.Ciphertext,
            blob.KeyId,
            Aad("tenant-a", record.Response!.Sha256)));
    }

    [Fact]
    public void Encryption_fails_closed_without_key_material()
    {
        Assert.Throws<InvalidOperationException>(
            () => new AesGcmEvidenceProtector(new EvidenceEncryptionOptions()));
        Assert.Throws<InvalidOperationException>(
            () => new AesGcmEvidenceProtector(new EvidenceEncryptionOptions
            {
                Base64Key = Convert.ToBase64String(new byte[16])
            }));
    }

    [Fact]
    public async Task A_storage_failure_is_explicit_and_persisted_as_failed()
    {
        var harness = CreateHarness();
        harness.Blobs.Fail = true;

        var outcome = await harness.Service.CaptureAsync(Input("{}", "ok"));

        Assert.Equal(EvidenceCaptureStatus.Failed, outcome.Status);
        Assert.False(outcome.Complete);
        Assert.Contains("failed", outcome.Summary, StringComparison.OrdinalIgnoreCase);

        var record = await harness.Repository.FindAsync("tenant-a", outcome.EvidenceId);
        Assert.NotNull(record);
        Assert.Equal(EvidenceCaptureStatus.Failed, record.Status);
        Assert.NotNull(record.FailureReason);
        Assert.Contains("capture-failed", record.Labels);
    }

    [Fact]
    public async Task A_failure_to_persist_the_failure_record_throws()
    {
        var harness = CreateHarness();
        harness.Repository.Fail = true;

        await Assert.ThrowsAsync<EvidenceCaptureException>(
            () => harness.Service.CaptureAsync(Input("{}", "ok")));
    }

    [Fact]
    public async Task Distinct_content_hashes_are_content_addressed()
    {
        var harness = CreateHarness();
        var first = await harness.Service.CaptureAsync(Input("request-1", "response-1"));
        var second = await harness.Service.CaptureAsync(Input("request-2", "response-2"));

        var firstRecord = await harness.Repository.FindAsync("tenant-a", first.EvidenceId);
        var secondRecord = await harness.Repository.FindAsync("tenant-a", second.EvidenceId);

        Assert.NotEqual(firstRecord!.Request!.Sha256, secondRecord!.Request!.Sha256);
        Assert.NotEqual(firstRecord.Response!.Sha256, secondRecord.Response!.Sha256);
    }

    [Fact]
    public async Task Identical_content_is_decryptable_for_every_evidence_item()
    {
        var harness = CreateHarness();
        var first = await harness.Service.CaptureAsync(Input("{}", "identical-response"));
        var second = await harness.Service.CaptureAsync(Input("{}", "identical-response"));

        var firstRecord = await harness.Repository.FindAsync("tenant-a", first.EvidenceId);
        var secondRecord = await harness.Repository.FindAsync("tenant-a", second.EvidenceId);
        Assert.Equal(firstRecord!.Response!.Sha256, secondRecord!.Response!.Sha256);

        var firstRead = await harness.Reader.ReadAsync(
            "tenant-a", EngagementId, first.EvidenceId, EvidenceDirection.Response);
        var secondRead = await harness.Reader.ReadAsync(
            "tenant-a", EngagementId, second.EvidenceId, EvidenceDirection.Response);

        Assert.Equal("identical-response", firstRead.Content);
        Assert.Equal(firstRead.Content, secondRead.Content);
    }

    [Fact]
    public async Task Legacy_evidence_bound_to_the_evidence_id_is_still_readable()
    {
        var harness = CreateHarness();
        var outcome = await harness.Service.CaptureAsync(Input("{}", "legacy-body"));
        var record = await harness.Repository.FindAsync("tenant-a", outcome.EvidenceId);
        var legacy = harness.Protector.Protect(
            Encoding.UTF8.GetBytes("legacy-body"),
            $"{record!.TenantId}|{record.EngagementId:D}|{record.Id:D}|{EvidenceDirection.Response}");
        await harness.Blobs.AddAsync(
            record.TenantId,
            new EvidenceBlob(
                record.Response!.Sha256,
                legacy.Ciphertext,
                legacy.KeyId,
                "legacy-body"u8.Length,
                Now));

        var read = await harness.Reader.ReadAsync(
            "tenant-a", EngagementId, record.Id, EvidenceDirection.Response);

        Assert.Equal("legacy-body", read.Content);
    }

    [Fact]
    public void Options_reject_out_of_range_content_limits()
    {
        Assert.Throws<InvalidOperationException>(
            () => new EvidenceCaptureOptions { MaxContentBytes = 10 }.Validate());
        Assert.Throws<InvalidOperationException>(
            () => new EvidenceCaptureOptions { MaxContentBytes = 64 * 1024 * 1024 }.Validate());
    }

    private static EvidenceCaptureInput Input(string request, string response) => new(
        "tenant-a",
        EngagementId,
        "worker-7",
        ToolId,
        "http.get",
        1,
        "http.get",
        "corr-1",
        "app.lab.example",
        443,
        request,
        response,
        "application/json",
        IsError: false);

    private static string Decrypt(
        Harness harness,
        EvidenceRecord record,
        EvidenceDirection direction)
    {
        var reference = direction == EvidenceDirection.Request ? record.Request : record.Response;
        var blob = harness.Blobs.FindAsync("tenant-a", reference!.Sha256).GetAwaiter().GetResult();
        return Encoding.UTF8.GetString(harness.Protector.Unprotect(
            blob!.Ciphertext,
            blob.KeyId,
            Aad("tenant-a", reference.Sha256)));
    }

    private static string Aad(string tenant, string sha256) => $"{tenant}|{sha256}";

    private static Harness CreateHarness(int maxContentBytes = 4096)
    {
        var repository = new InMemoryEvidenceRepository();
        var blobs = new InMemoryEvidenceBlobStore();
        var protector = new AesGcmEvidenceProtector(new EvidenceEncryptionOptions
        {
            KeyId = "test-key-v1",
            Base64Key = Convert.ToBase64String(SHA256.HashData("trex-evidence-test"u8.ToArray()))
        });
        var service = new EvidenceCaptureService(
            new RedactingEvidenceRedactor(),
            protector,
            blobs,
            repository,
            new FixedClock(),
            new EvidenceCaptureOptions { MaxContentBytes = maxContentBytes });
        var reader = new EvidenceReader(repository, blobs, protector);
        return new Harness(service, reader, repository, blobs, protector);
    }

    private sealed record Harness(
        EvidenceCaptureService Service,
        IEvidenceReader Reader,
        InMemoryEvidenceRepository Repository,
        InMemoryEvidenceBlobStore Blobs,
        IEvidenceProtector Protector);

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class InMemoryEvidenceRepository : IEvidenceRepository
    {
        private readonly Dictionary<(string Tenant, Guid Id), EvidenceRecord> _records = [];

        public bool Fail { get; set; }

        public Task AddAsync(EvidenceRecord record, CancellationToken cancellationToken = default)
        {
            if (Fail)
            {
                throw new InvalidOperationException("database unavailable");
            }

            _records[(record.TenantId, record.Id)] = record;
            return Task.CompletedTask;
        }

        public Task<EvidenceRecord?> FindAsync(
            string tenantId,
            Guid evidenceId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _records.TryGetValue((tenantId, evidenceId), out var record) ? record : null);

        public Task<IReadOnlyList<EvidenceRecord>> ListForEngagementAsync(
            string tenantId,
            Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EvidenceRecord>>(
                _records.Values
                    .Where(record => record.TenantId == tenantId && record.EngagementId == engagementId)
                    .ToArray());
    }

    private sealed class InMemoryEvidenceBlobStore : IEvidenceBlobStore
    {
        private readonly Dictionary<(string Tenant, string Sha256), EvidenceBlob> _blobs = [];

        public bool Fail { get; set; }

        public Task AddAsync(
            string tenantId,
            EvidenceBlob blob,
            CancellationToken cancellationToken = default)
        {
            if (Fail)
            {
                throw new InvalidOperationException("object storage unavailable");
            }

            _blobs[(tenantId, blob.Sha256)] = blob;
            return Task.CompletedTask;
        }

        public Task<EvidenceBlob?> FindAsync(
            string tenantId,
            string sha256,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _blobs.TryGetValue((tenantId, sha256), out var blob) ? blob : null);
    }
}