using System.Net;
using System.Text;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Evidence;
using Trex.Application.Sandbox;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Evidence;
using Trex.Infrastructure.Evidence;

namespace Trex.Infrastructure.Tests.Evidence;

public sealed class BrowserCaptureServiceTests
{
    private static readonly Guid EngagementId = Guid.Parse("10101010-1010-1010-1010-101010101010");
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 21, 0, 0, TimeSpan.Zero);
    private static readonly ActorContext Operator = new("operator-1", AuditActorCategory.Human);
    private const string TargetHost = "app.lab.example";

    [Fact]
    public async Task Start_capture_and_stop_are_explicit_and_audited()
    {
        var harness = new Harness();

        var session = await harness.StartAsync();
        var result = await harness.CaptureAsync(session.Id);
        var stopped = await harness.StopAsync(session.Id);

        Assert.Equal(Operator.Id, session.StartedBy);
        Assert.True(result.EvidenceId != Guid.Empty);
        Assert.Equal(BrowserCaptureState.Stopped, stopped.State);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "browser.capture.started");
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "browser.capture.recorded");
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "browser.capture.stopped");
    }

    [Fact]
    public async Task Credentials_and_cookies_are_redacted_before_storage()
    {
        var harness = new Harness();
        var session = await harness.StartAsync();

        var result = await harness.CaptureAsync(
            session.Id,
            requestHeaders: "Authorization: Bearer supersecrettoken\nCookie: session=abc123");
        var text = harness.ReadEvidence(result.EvidenceId);

        Assert.DoesNotContain("supersecrettoken", text, StringComparison.Ordinal);
        Assert.DoesNotContain("abc123", text, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", text, StringComparison.Ordinal);
        Assert.Contains("status=Redacted", harness.LastAuditReason("browser.capture.recorded"));
    }

    [Fact]
    public async Task Only_the_starter_can_capture_or_stop()
    {
        var harness = new Harness();
        var session = await harness.StartAsync();
        var other = new ActorContext("operator-2", AuditActorCategory.Human);

        await Assert.ThrowsAsync<BrowserCaptureDeniedException>(
            () => harness.Service.CaptureAsync(
                "tenant-a", session.Id, Request(), other, "corr"));
        await Assert.ThrowsAsync<BrowserCaptureDeniedException>(
            () => harness.Service.StopAsync(
                "tenant-a", session.Id, other, "corr"));
    }

    [Fact]
    public async Task Traffic_to_another_host_is_denied()
    {
        var harness = new Harness();
        var session = await harness.StartAsync();

        await Assert.ThrowsAsync<BrowserCaptureDeniedException>(
            () => harness.CaptureAsync(session.Id, host: "evil.test"));
        Assert.Contains(harness.Audit.Entries, entry =>
            entry.Action == "browser.capture.denied" && entry.Outcome == AuditOutcome.Denied);
    }

    [Fact]
    public async Task The_egress_authorizer_denies_out_of_scope_capture()
    {
        var harness = new Harness();
        var session = await harness.StartAsync();
        harness.Egress.Deny = true;

        await Assert.ThrowsAsync<BrowserCaptureDeniedException>(
            () => harness.CaptureAsync(session.Id));
        Assert.Contains(harness.Audit.Entries, entry =>
            entry.Action == "browser.capture.request.denied");
    }

    [Fact]
    public async Task A_stopped_session_rejects_further_capture()
    {
        var harness = new Harness();
        var session = await harness.StartAsync();
        await harness.StopAsync(session.Id);

        await Assert.ThrowsAsync<BrowserCaptureDeniedException>(
            () => harness.CaptureAsync(session.Id));
    }

    [Fact]
    public async Task Binary_content_is_omitted_with_a_marker()
    {
        var harness = new Harness();
        var session = await harness.StartAsync();

        var result = await harness.CaptureAsync(
            session.Id,
            responseBody: "PDF-SECRET",
            responseContentType: "application/pdf");
        var text = harness.ReadEvidence(result.EvidenceId);

        Assert.True(result.Omitted);
        Assert.False(result.Complete);
        Assert.Contains("[BINARY CONTENT OMITTED", text, StringComparison.Ordinal);
        Assert.DoesNotContain("PDF-SECRET", text, StringComparison.Ordinal);
        Assert.Contains("omitted=True", harness.LastAuditReason("browser.capture.recorded"));
    }

    [Fact]
    public async Task Oversized_text_is_truncated_and_marked()
    {
        var harness = new Harness(maxBodyBytes: 1024);
        var session = await harness.StartAsync();

        var result = await harness.CaptureAsync(session.Id, responseBody: new string('x', 5000));
        var text = harness.ReadEvidence(result.EvidenceId);

        Assert.True(result.Truncated);
        Assert.Contains("[TRUNCATED]", text, StringComparison.Ordinal);
        Assert.Contains("truncated=True", harness.LastAuditReason("browser.capture.recorded"));
    }

    [Fact]
    public async Task A_second_active_session_for_the_same_engagement_is_denied()
    {
        var harness = new Harness();
        await harness.StartAsync();

        await Assert.ThrowsAsync<BrowserCaptureDeniedException>(() => harness.StartAsync());
    }

    private sealed class Harness
    {
        private readonly AesGcmEvidenceProtector _protector;
        private readonly InMemoryEvidenceRepository _repository;
        private readonly InMemoryEvidenceBlobStore _blobs;

        public Harness(int maxBodyBytes = 64 * 1024)
        {
            _protector = new AesGcmEvidenceProtector(new EvidenceEncryptionOptions
            {
                KeyId = "test-key-v1",
                Base64Key = Convert.ToBase64String(
                    System.Security.Cryptography.SHA256.HashData("browser-test"u8.ToArray()))
            });
            _repository = new InMemoryEvidenceRepository();
            _blobs = new InMemoryEvidenceBlobStore();
            Audit = new CapturingAuditLog();
            var clock = new FixedClock();
            Egress = new StubEgress();
            var evidence = new EvidenceCaptureService(
                new RedactingEvidenceRedactor(),
                _protector,
                _blobs,
                _repository,
                clock,
                new EvidenceCaptureOptions { MaxContentBytes = 256 * 1024 });
            Service = new BrowserCaptureService(
                new InMemorySessionStore(),
                Egress,
                evidence,
                new AuditService(Audit, clock),
                clock,
                new BrowserCaptureOptions { MaxBodyBytes = maxBodyBytes });
        }

        public CapturingAuditLog Audit { get; }

        public StubEgress Egress { get; }

        public BrowserCaptureService Service { get; }

        public Task<BrowserCaptureSession> StartAsync() =>
            Service.StartAsync(
                "tenant-a", EngagementId, TargetHost, 443, Operator, "corr-start");

        public Task<BrowserCaptureResult> CaptureAsync(
            Guid sessionId,
            string requestHeaders = "Accept: text/html",
            string requestBody = "{}",
            string requestContentType = "application/json",
            string responseHeaders = "Content-Type: text/html",
            string responseBody = "<html>ok</html>",
            string responseContentType = "text/html",
            string host = TargetHost) =>
            Service.CaptureAsync(
                "tenant-a",
                sessionId,
                new BrowserCaptureRequest(
                    "GET",
                    $"https://{host}/",
                    host,
                    443,
                    requestHeaders,
                    requestBody,
                    requestContentType,
                    responseHeaders,
                    responseBody,
                    responseContentType),
                Operator,
                "corr-capture");

        public Task<BrowserCaptureSession> StopAsync(Guid sessionId) =>
            Service.StopAsync("tenant-a", sessionId, Operator, "corr-stop", "review complete");

        public string ReadEvidence(Guid evidenceId)
        {
            var record = _repository.FindAsync("tenant-a", evidenceId)
                .GetAwaiter().GetResult()!;
            var builder = new StringBuilder();
            foreach (var direction in new[] { EvidenceDirection.Request, EvidenceDirection.Response })
            {
                var reference = direction == EvidenceDirection.Request
                    ? record.Request
                    : record.Response;
                var blob = _blobs.FindAsync("tenant-a", reference!.Sha256)
                    .GetAwaiter().GetResult()!;
                var aad = $"tenant-a|{record.EngagementId:D}|{record.Id:D}|{direction}";
                builder.Append(Encoding.UTF8.GetString(
                    _protector.Unprotect(blob.Ciphertext, blob.KeyId, aad)));
                builder.Append('\n');
            }

            return builder.ToString();
        }

        public string LastAuditReason(string action) =>
            Audit.Entries.Last(entry => entry.Action == action).Reason ?? string.Empty;
    }

    private static BrowserCaptureRequest Request() => new(
        "GET",
        $"https://{TargetHost}/",
        TargetHost,
        443,
        "Accept: text/html",
        "{}",
        "application/json",
        "Content-Type: text/html",
        "<html>ok</html>",
        "text/html");

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class StubEgress : IEgressAuthorizer
    {
        public bool Deny { get; set; }

        public Task<EgressAuthorization> AuthorizeAsync(
            string tenantId,
            Guid engagementId,
            string host,
            int port,
            string correlationId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                Deny || !string.Equals(host, TargetHost, StringComparison.Ordinal)
                    ? EgressAuthorization.Deny("scope", host, port, "out of scope")
                    : EgressAuthorization.Allow(
                        "scope", host, port, [IPAddress.Loopback], "allowed", "roe:1"));
    }

    private sealed class InMemorySessionStore : IBrowserCaptureSessionStore
    {
        private readonly Dictionary<(string Tenant, Guid Id), BrowserCaptureSession> _sessions = [];

        public Task AddAsync(
            BrowserCaptureSession session, CancellationToken cancellationToken = default)
        {
            _sessions[(session.TenantId, session.Id)] = session;
            return Task.CompletedTask;
        }

        public Task<BrowserCaptureSession?> FindAsync(
            string tenantId, Guid sessionId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _sessions.TryGetValue((tenantId, sessionId), out var session) ? session : null);

        public Task<BrowserCaptureSession?> FindActiveAsync(
            string tenantId, Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _sessions.Values.FirstOrDefault(session =>
                    session.TenantId == tenantId
                    && session.EngagementId == engagementId
                    && session.IsActive));

        public Task SaveAsync(
            BrowserCaptureSession session, long expectedRevision,
            CancellationToken cancellationToken = default)
        {
            _sessions[(session.TenantId, session.Id)] = session;
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryEvidenceRepository : IEvidenceRepository
    {
        private readonly Dictionary<(string Tenant, Guid Id), EvidenceRecord> _records = [];

        public Task AddAsync(EvidenceRecord record, CancellationToken cancellationToken = default)
        {
            _records[(record.TenantId, record.Id)] = record;
            return Task.CompletedTask;
        }

        public Task<EvidenceRecord?> FindAsync(
            string tenantId, Guid evidenceId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _records.TryGetValue((tenantId, evidenceId), out var record) ? record : null);

        public Task<IReadOnlyList<EvidenceRecord>> ListForEngagementAsync(
            string tenantId, Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EvidenceRecord>>(
                _records.Values.Where(record =>
                    record.TenantId == tenantId && record.EngagementId == engagementId).ToArray());
    }

    private sealed class InMemoryEvidenceBlobStore : IEvidenceBlobStore
    {
        private readonly Dictionary<(string Tenant, string Sha), EvidenceBlob> _blobs = [];

        public Task AddAsync(
            string tenantId, EvidenceBlob blob,
            CancellationToken cancellationToken = default)
        {
            _blobs[(tenantId, blob.Sha256)] = blob;
            return Task.CompletedTask;
        }

        public Task<EvidenceBlob?> FindAsync(
            string tenantId, string sha256,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _blobs.TryGetValue((tenantId, sha256), out var blob) ? blob : null);
    }

    private sealed class CapturingAuditLog : IAuditLog
    {
        public List<AuditEntry> Entries { get; } = [];

        public Task<AuditEntry> AppendAsync(
            AuditEntryDraft draft, CancellationToken cancellationToken = default)
        {
            var entry = AuditEntry.Rehydrate(
                draft.TenantId, Entries.Count + 1, draft.EngagementId, draft.ActorId,
                draft.ActorCategory, draft.Action, draft.OccurredAtUtc, draft.CorrelationId,
                draft.Outcome, draft.Reason, new string('0', 64), new string('1', 64));
            Entries.Add(entry);
            return Task.FromResult(entry);
        }

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId, string? engagementId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>(
                Entries.Where(entry => entry.TenantId == tenantId).ToArray());

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}