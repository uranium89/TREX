using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Domain.Audit;

namespace Trex.Governance.Tests.Identity;

public sealed class ApiKeyServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);
    private static readonly ActorContext Admin = new("admin-1", AuditActorCategory.Human);

    [Fact]
    public async Task Create_returns_plaintext_once_and_stores_only_hash()
    {
        var harness = Create();
        var created = await harness.Service.CreateAsync(
            "tenant-a", "scanner", Capabilities(), null, Admin, "corr");

        Assert.Equal(43, created.PlaintextKey.Length);
        Assert.Equal(
            SessionService.Hash(created.PlaintextKey),
            harness.Repository.Find(created.Id).KeyHash);
        Assert.NotEqual(created.PlaintextKey, harness.Repository.Find(created.Id).KeyHash);
    }

    [Fact]
    public async Task Validate_accepts_fresh_key_and_returns_capabilities()
    {
        var harness = Create();
        var created = await harness.Service.CreateAsync(
            "tenant-a", "scanner", Capabilities(), null, Admin, "corr");

        var result = await harness.Service.ValidateAsync(created.PlaintextKey);

        Assert.NotNull(result);
        Assert.Equal("tenant-a", result.TenantId);
        Assert.Equal(created.Id, result.Id);
        Assert.Contains(Capability.ReadEvidence, result.Capabilities);
        Assert.Contains(Capability.RunEngagement, result.Capabilities);
    }

    [Fact]
    public async Task Validate_rejects_unknown_key()
    {
        var harness = Create();

        Assert.Null(await harness.Service.ValidateAsync("not-a-real-key"));
        Assert.Null(await harness.Service.ValidateAsync(string.Empty));
    }

    [Fact]
    public async Task Validate_rejects_expired_key()
    {
        var harness = Create();
        var created = await harness.Service.CreateAsync(
            "tenant-a", "scanner", Capabilities(), Now.AddMinutes(30), Admin, "corr");

        harness.Clock.UtcNow = Now.AddMinutes(31);

        Assert.Null(await harness.Service.ValidateAsync(created.PlaintextKey));
    }

    [Fact]
    public async Task Validate_rejects_revoked_key()
    {
        var harness = Create();
        var created = await harness.Service.CreateAsync(
            "tenant-a", "scanner", Capabilities(), null, Admin, "corr");
        await harness.Service.RevokeAsync("tenant-a", created.Id, Admin, "corr");

        Assert.Null(await harness.Service.ValidateAsync(created.PlaintextKey));
    }

    [Fact]
    public async Task Rotate_invalidates_old_key_and_issues_new()
    {
        var harness = Create();
        var created = await harness.Service.CreateAsync(
            "tenant-a", "scanner", Capabilities(), null, Admin, "corr");

        var rotated = await harness.Service.RotateAsync("tenant-a", created.Id, Admin, "corr");

        Assert.NotEqual(created.PlaintextKey, rotated.PlaintextKey);
        Assert.Null(await harness.Service.ValidateAsync(created.PlaintextKey));
        Assert.NotNull(await harness.Service.ValidateAsync(rotated.PlaintextKey));
    }

    [Fact]
    public async Task Validation_updates_last_used_throttled()
    {
        var harness = Create();
        var created = await harness.Service.CreateAsync(
            "tenant-a", "scanner", Capabilities(), null, Admin, "corr");
        harness.Clock.UtcNow = harness.Clock.UtcNow.AddMinutes(2);

        Assert.NotNull(await harness.Service.ValidateAsync(created.PlaintextKey));

        var key = Assert.Single(await harness.Service.ListAsync("tenant-a"));
        Assert.Equal(harness.Clock.UtcNow, key.LastUsedAtUtc);
    }

    [Fact]
    public async Task Revoked_key_cannot_be_rotated()
    {
        var harness = Create();
        var created = await harness.Service.CreateAsync(
            "tenant-a", "scanner", Capabilities(), null, Admin, "corr");
        await harness.Service.RevokeAsync("tenant-a", created.Id, Admin, "corr");

        await Assert.ThrowsAsync<AgentKeyStateException>(
            () => harness.Service.RotateAsync("tenant-a", created.Id, Admin, "corr"));

        var listed = await harness.Service.ListAsync("tenant-a");
        Assert.NotNull(Assert.Single(listed).RevokedAtUtc);
    }

    [Fact]
    public async Task Non_human_create_is_rejected()
    {
        var harness = Create();
        var model = new ActorContext("model-1", AuditActorCategory.Model);

        await Assert.ThrowsAsync<AgentKeyAuthorizationException>(() =>
            harness.Service.CreateAsync("tenant-a", "scanner", Capabilities(), null, model, "corr"));
    }

    [Fact]
    public async Task Unknown_capability_is_rejected()
    {
        var harness = Create();
        var unknown = new HashSet<Capability> { Capability.ReadEvidence, (Capability)999 };

        await Assert.ThrowsAsync<ArgumentException>(() =>
            harness.Service.CreateAsync("tenant-a", "scanner", unknown, null, Admin, "corr"));
    }

    [Fact]
    public async Task Create_and_revoke_audit_with_human_actor()
    {
        var harness = Create();
        var created = await harness.Service.CreateAsync(
            "tenant-a", "scanner", Capabilities(), null, Admin, "corr");
        await harness.Service.RevokeAsync("tenant-a", created.Id, Admin, "corr");

        Assert.Contains(harness.Audit.Entries, entry =>
            entry.Action == "agent_key.created" && entry.ActorCategory == AuditActorCategory.Human);
        Assert.Contains(harness.Audit.Entries, entry =>
            entry.Action == "agent_key.revoked" && entry.ActorCategory == AuditActorCategory.Human);
        Assert.DoesNotContain(created.PlaintextKey, string.Join('\n', harness.Audit.Entries.Select(entry => entry.Reason)));
    }

    private static HashSet<Capability> Capabilities() =>
        new HashSet<Capability> { Capability.ReadEvidence, Capability.RunEngagement };

    private static Harness Create()
    {
        var repository = new FakeApiKeyRepository();
        var audit = new CapturingAuditLog();
        var clock = new MutableClock();
        return new Harness(
            new ApiKeyService(repository, new AuditService(audit, clock), clock),
            repository,
            audit,
            clock);
    }

    private sealed record Harness(
        ApiKeyService Service,
        FakeApiKeyRepository Repository,
        CapturingAuditLog Audit,
        MutableClock Clock);

    private sealed class MutableClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = Now;
    }

    private sealed class FakeApiKeyRepository : IApiKeyRepository
    {
        private readonly Dictionary<Guid, ApiKeyCredential> _items = [];
        private readonly Dictionary<string, Guid> _byHash = new(StringComparer.Ordinal);

        public ApiKeyCredential Find(Guid id) => _items[id];

        public Task<ApiKeyCredential?> FindByHashAsync(
            string keyHash,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _byHash.TryGetValue(keyHash, out var id) && _items.TryGetValue(id, out var credential)
                    ? credential
                    : null);

        public Task<ApiKeyCredential?> FindByIdAsync(
            string tenantId,
            Guid id,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _items.TryGetValue(id, out var credential) && credential.TenantId == tenantId
                    ? credential
                    : null);

        public Task<IReadOnlyList<ApiKeyCredential>> ListAsync(
            string tenantId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ApiKeyCredential>>(
                _items.Values.Where(credential => credential.TenantId == tenantId).ToArray());

        public Task AddAsync(ApiKeyCredential credential, CancellationToken cancellationToken = default)
        {
            _items[credential.Id] = credential;
            _byHash[credential.KeyHash] = credential.Id;
            return Task.CompletedTask;
        }

        public Task SaveAsync(ApiKeyCredential credential, CancellationToken cancellationToken = default)
        {
            if (!_items.TryGetValue(credential.Id, out var existing))
            {
                throw new InvalidOperationException("Agent credential no longer exists.");
            }

            _byHash.Remove(existing.KeyHash);
            _items[credential.Id] = credential;
            _byHash[credential.KeyHash] = credential.Id;
            return Task.CompletedTask;
        }
    }

    private sealed class CapturingAuditLog : IAuditLog
    {
        public List<AuditEntryDraft> Entries { get; } = [];

        public Task<AuditEntry> AppendAsync(
            AuditEntryDraft draft,
            CancellationToken cancellationToken = default)
        {
            Entries.Add(draft);
            return Task.FromResult(AuditEntry.Create(
                draft.TenantId, Entries.Count, draft.EngagementId, draft.ActorId,
                draft.ActorCategory, draft.Action, draft.OccurredAtUtc, draft.CorrelationId,
                draft.Outcome, draft.Reason, AuditHashChain.GenesisHash));
        }

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId,
            string? engagementId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>([]);

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(AuditVerificationResult.Valid(0));
    }
}