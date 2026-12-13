using Trex.Application.Audit;
using Trex.Application.Identity;
using Trex.Application.Security;
using Trex.Application.Time;
using Trex.Domain.Audit;

using Trex.Domain.Identity;
namespace Trex.Infrastructure.Tests.Security;

public sealed class SecretServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 23, 30, 0, TimeSpan.Zero);
    private static readonly AuthenticatedUser Admin =
        AuthenticatedUser.Create("admin-1", "tenant-a", [TrexRole.Admin]);
    private static readonly AuthenticatedUser Operator =
        AuthenticatedUser.Create("operator-1", "tenant-a", [TrexRole.Operator]);

    [Fact]
    public async Task Secrets_are_encrypted_at_rest_and_readable_by_authorized_users()
    {
        var harness = new Harness();

        await harness.Service.PutAsync(
            Admin, "tenant-a", "jira-api-key", "super-secret", "corr");
        var value = await harness.Service.GetAsync(
            Admin, "tenant-a", "jira-api-key", "corr");

        Assert.Equal("super-secret", value);
        var stored = (await harness.Repository.FindAsync("tenant-a", "jira-api-key"))!;
        Assert.DoesNotContain("super-secret", stored.EnvelopeJson, StringComparison.Ordinal);
        Assert.Contains("ciphertext", stored.EnvelopeJson, StringComparison.Ordinal);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "secret.written");
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "secret.read");
    }

    [Fact]
    public async Task A_user_without_integration_capability_cannot_read_or_write()
    {
        var harness = new Harness();
        await harness.Service.PutAsync(Admin, "tenant-a", "key", "value", "corr");

        await Assert.ThrowsAsync<AuthorizationDeniedException>(
            () => harness.Service.GetAsync(Operator, "tenant-a", "key", "corr"));
        await Assert.ThrowsAsync<AuthorizationDeniedException>(
            () => harness.Service.PutAsync(Operator, "tenant-a", "key-2", "value", "corr"));
    }

    [Fact]
    public async Task Cross_tenant_access_is_denied()
    {
        var harness = new Harness();
        await harness.Service.PutAsync(Admin, "tenant-a", "key", "value", "corr");

        await Assert.ThrowsAsync<AuthorizationDeniedException>(
            () => harness.Service.GetAsync(Admin, "tenant-b", "key", "corr"));
    }

    [Fact]
    public async Task Rotation_re_wraps_with_the_active_key()
    {
        var harness = new Harness();
        await harness.Service.PutAsync(Admin, "tenant-a", "key", "value", "corr");
        var before = (await harness.Repository.FindAsync("tenant-a", "key"))!;

        var rotated = new Harness(new Dictionary<string, string>
        {
            ["k1"] = Key(1),
            ["k2"] = Key(2)
        }, "k2", harness.Repository);
        await rotated.Service.RotateAsync(Admin, "tenant-a", "key", "corr");
        var after = (await harness.Repository.FindAsync("tenant-a", "key"))!;

        Assert.NotEqual(before.EnvelopeJson, after.EnvelopeJson);
        Assert.Contains("\"keyId\":\"k2\"", after.EnvelopeJson, StringComparison.Ordinal);
        Assert.Equal(
            "value",
            await rotated.Service.GetAsync(Admin, "tenant-a", "key", "corr"));
    }

    [Fact]
    public async Task A_missing_secret_is_explicit()
    {
        var harness = new Harness();

        await Assert.ThrowsAsync<SecretNotFoundException>(
            () => harness.Service.GetAsync(Admin, "tenant-a", "missing", "corr"));
    }

    private static string Key(byte value) =>
        Convert.ToBase64String(Enumerable.Repeat(value, 32).ToArray());

    private sealed class Harness
    {
        public Harness(
            Dictionary<string, string>? keys = null,
            string activeKey = "k1",
            InMemorySecretRepository? repository = null)
        {
            Repository = repository ?? new InMemorySecretRepository();
            Audit = new CapturingAuditLog();
            var clock = new FixedClock();
            var provider = new AesKekWrappingKeyProvider(
                keys ?? new Dictionary<string, string> { ["k1"] = Key(1) },
                activeKey);
            Service = new SecretService(
                Repository,
                new EnvelopeEncryptionService(provider),
                new RbacAuthorizationService(),
                new AuditService(Audit, clock),
                clock);
        }

        public InMemorySecretRepository Repository { get; }

        public CapturingAuditLog Audit { get; }

        public SecretService Service { get; }
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class InMemorySecretRepository : ISecretRepository
    {
        private readonly Dictionary<(string Tenant, string Name), SecretEntry> _entries = [];

        public Task<SecretEntry?> FindAsync(
            string tenantId, string name,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _entries.TryGetValue((tenantId, name), out var entry) ? entry : null);

        public Task<IReadOnlyList<SecretEntry>> ListAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SecretEntry>>(
                _entries.Values.Where(entry => entry.TenantId == tenantId).ToArray());

        public Task AddAsync(
            SecretEntry entry, CancellationToken cancellationToken = default)
        {
            _entries[(entry.TenantId, entry.Name)] = entry;
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            SecretEntry entry, CancellationToken cancellationToken = default)
        {
            _entries[(entry.TenantId, entry.Name)] = entry;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(
            string tenantId, string name, CancellationToken cancellationToken = default)
        {
            _entries.Remove((tenantId, name));
            return Task.CompletedTask;
        }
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