using System.Text;

using Trex.Application.Archive;
using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Evidence;
using Trex.Application.Findings;
using Trex.Application.Graph;
using Trex.Application.Identity;
using Trex.Application.Retention;
using Trex.Application.Security;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Evidence;
using Trex.Domain.Findings;
using Trex.Domain.Graph;
using Trex.Domain.Identity;
using Trex.Infrastructure.Archive;
namespace Trex.Infrastructure.Tests.Archive;

public sealed class ArchiveServiceTests
{
    private static readonly Guid EngagementId = Guid.Parse("12121212-1212-1212-1212-121212121212");
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);
    private static readonly AuthenticatedUser Admin =
        AuthenticatedUser.Create("admin-1", "tenant-a", [TrexRole.Admin]);
    private static readonly AuthenticatedUser Operator =
        AuthenticatedUser.Create("operator-1", "tenant-a", [TrexRole.Operator]);

    [Fact]
    public async Task A_completed_engagement_is_archived_encrypted_and_verified()
    {
        await using var harness = new Harness();

        var archive = await harness.Service.ArchiveAsync(
            Admin, "tenant-a", EngagementId, "corr");

        Assert.Equal(ArchiveStatus.Verified, archive.Status);
        Assert.NotEmpty(archive.CiphertextSha256);
        Assert.True(File.Exists(Path.Combine(harness.Root, archive.StoragePath)));
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "engagement.archived");

        var ciphertext = await File.ReadAllBytesAsync(Path.Combine(harness.Root, archive.StoragePath));
        Assert.DoesNotContain("super-secret", Encoding.UTF8.GetString(ciphertext), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Restore_creates_a_non_running_draft_and_is_idempotent()
    {
        await using var harness = new Harness();
        var archive = await harness.Service.ArchiveAsync(Admin, "tenant-a", EngagementId, "corr");

        var first = await harness.Service.RestoreAsync(Admin, "tenant-a", archive.Id, "corr");
        var second = await harness.Service.RestoreAsync(Admin, "tenant-a", archive.Id, "corr");

        Assert.Equal(first.EngagementId, second.EngagementId);
        Assert.True(second.AlreadyRestored);
        var restored = await harness.Engagements.FindAsync("tenant-a", first.EngagementId);
        Assert.NotNull(restored);
        Assert.Equal(EngagementState.Draft, restored.State);
        Assert.StartsWith("Restored:", restored.Name, StringComparison.Ordinal);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "engagement.restored");
    }

    [Fact]
    public async Task An_active_legal_hold_blocks_archiving()
    {
        await using var harness = new Harness();
        await harness.Retention.AddHoldAsync(LegalHold.Create(
            Guid.NewGuid(), "tenant-a", LegalHoldScope.Engagement, EngagementId,
            "investigation", "legal", Now));

        await Assert.ThrowsAsync<ArchiveBlockedException>(
            () => harness.Service.ArchiveAsync(Admin, "tenant-a", EngagementId, "corr"));
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "engagement.archive.blocked");
    }

    [Fact]
    public async Task A_tampered_archive_fails_restore()
    {
        await using var harness = new Harness();
        var archive = await harness.Service.ArchiveAsync(Admin, "tenant-a", EngagementId, "corr");
        var path = Path.Combine(harness.Root, archive.StoragePath);
        var bytes = await File.ReadAllBytesAsync(path);
        bytes[^1] ^= 0xff;
        await File.WriteAllBytesAsync(path, bytes);

        await Assert.ThrowsAsync<ArchiveIntegrityException>(
            () => harness.Service.RestoreAsync(Admin, "tenant-a", archive.Id, "corr"));
    }

    [Fact]
    public async Task Cross_tenant_and_unauthorized_access_is_denied()
    {
        await using var harness = new Harness();
        var archive = await harness.Service.ArchiveAsync(Admin, "tenant-a", EngagementId, "corr");

        await Assert.ThrowsAsync<AuthorizationDeniedException>(
            () => harness.Service.RestoreAsync(Admin, "tenant-b", archive.Id, "corr"));
        await Assert.ThrowsAsync<AuthorizationDeniedException>(
            () => harness.Service.ArchiveAsync(Operator, "tenant-a", EngagementId, "corr"));
        await Assert.ThrowsAsync<AuthorizationDeniedException>(
            () => harness.Service.RestoreAsync(Operator, "tenant-a", archive.Id, "corr"));
    }

    [Fact]
    public async Task A_failed_archive_is_recorded_and_can_be_retried()
    {
        await using var harness = new Harness();
        harness.Store.Fail = true;

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => harness.Service.ArchiveAsync(Admin, "tenant-a", EngagementId, "corr"));
        Assert.Contains(harness.Records.Items, archive => archive.Status == ArchiveStatus.Failed);

        harness.Store.Fail = false;
        var retried = await harness.Service.ArchiveAsync(Admin, "tenant-a", EngagementId, "corr");
        Assert.Equal(ArchiveStatus.Verified, retried.Status);
    }

    private sealed class Harness : IAsyncDisposable
    {
        public Harness()
        {
            Root = Directory.CreateTempSubdirectory("trex-archive-").FullName;
            Engagements = new InMemoryEngagementRepository(Engagement.Rehydrate(
                "tenant-a", EngagementId, "Customer web app", EngagementState.Completed,
                Now.AddDays(-10), Now.AddDays(-1), "operator-1", 4, null, null));
            Findings = new InMemoryFindingRepository();
            Evidence = new InMemoryEvidenceRepository();
            Retention = new InMemoryRetentionStore();
            Records = new InMemoryArchiveRecordRepository();
            Store = new FailingArchiveStore(new LocalFileArchiveStore(
                new LocalArchiveOptions { RootDirectory = Root }));
            Audit = new CapturingAuditLog();
            var clock = new FixedClock();
            var envelope = new EnvelopeEncryptionService(
                new AesKekWrappingKeyProvider(
                    new Dictionary<string, string>
                    {
                        ["k1"] = Convert.ToBase64String(Enumerable.Repeat((byte)1, 32).ToArray())
                    },
                    "k1"));
            Service = new ArchiveService(
                Engagements,
                Findings,
                new EmptyGraphRepository(),
                Evidence,
                new StubEvidenceReader(),
                Retention,
                Records,
                Store,
                envelope,
                new RbacAuthorizationService(),
                new AuditService(Audit, clock),
                clock);
        }

        public string Root { get; }

        public InMemoryEngagementRepository Engagements { get; }

        public InMemoryFindingRepository Findings { get; }

        public InMemoryEvidenceRepository Evidence { get; }

        public InMemoryRetentionStore Retention { get; }

        public InMemoryArchiveRecordRepository Records { get; }

        public FailingArchiveStore Store { get; }

        public CapturingAuditLog Audit { get; }

        public ArchiveService Service { get; }

        public ValueTask DisposeAsync()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort temp cleanup.
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class InMemoryEngagementRepository(Engagement initial) : IEngagementRepository
    {
        private readonly Dictionary<Guid, Engagement> _items = new() { [initial.Id] = initial };

        public Task<Engagement?> FindAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _items.TryGetValue(engagementId, out var engagement)
                    && engagement.TenantId == tenantId ? engagement : null);

        public Task<IReadOnlyList<Engagement>> ListAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Engagement>>(
                _items.Values.Where(item => item.TenantId == tenantId).ToArray());

        public Task AddAsync(Engagement engagement, CancellationToken cancellationToken = default)
        {
            _items[engagement.Id] = engagement;
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            Engagement engagement, long expectedVersion, CancellationToken cancellationToken = default)
        {
            _items[engagement.Id] = engagement;
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryFindingRepository : IFindingRepository
    {
        public Task AddAsync(Finding finding, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Finding?> FindAsync(
            string tenantId, Guid findingId, CancellationToken cancellationToken = default) =>
            Task.FromResult<Finding?>(null);

        public Task SaveAsync(
            Finding finding, long expectedRevision, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task AddTransitionAsync(
            FindingTransition transition, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Finding>> ListForEngagementAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Finding>>([
                Finding.Create(
                    Guid.NewGuid(), tenantId, engagementId, "Reflected input",
                    "Reflected input summary",
                    "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N",
                    9.1m, "CWE-79", "app.lab.example", 443,
                    FindingSourceKind.AgentProposal, "worker-1", "creator", Now)
            ]);

        public Task<IReadOnlyList<FindingTransition>> ListTransitionsAsync(
            string tenantId, Guid findingId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FindingTransition>>([]);

        public Task AddRetestAsync(
            FindingRetest retest, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<FindingRetest>> ListRetestsAsync(
            string tenantId, Guid findingId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FindingRetest>>([
                FindingRetest.Create(
                    Guid.NewGuid(), tenantId, findingId, FindingRetestResult.Fixed,
                    Now.AddDays(-1), "roe:1", "http-probe", 3, "operator-1", null,
                    FindingEvidenceReference.Create(
                        Guid.NewGuid(), EvidenceDirection.Response, new string('a', 64), "retest quote"))
            ]);
    }

    private sealed class InMemoryEvidenceRepository : IEvidenceRepository
    {
        public Task AddAsync(EvidenceRecord record, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<EvidenceRecord?> FindAsync(
            string tenantId, Guid evidenceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<EvidenceRecord?>(null);

        public Task<IReadOnlyList<EvidenceRecord>> ListForEngagementAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EvidenceRecord>>([
                EvidenceRecord.Create(
                    Guid.NewGuid(), tenantId, engagementId, "worker-1", Guid.NewGuid(),
                    "http.get", 1, "http.get", "corr", "app.lab.example", 443,
                    EvidenceCaptureStatus.Complete, null,
                    EvidenceContentReference.Create(
                        "text/plain", new string('b', 64), 10, "k1", EvidenceCaptureStatus.Complete),
                    EvidenceContentReference.Create(
                        "text/plain", new string('c', 64), 20, "k1", EvidenceCaptureStatus.Complete),
                    null, Now.AddDays(-2))
            ]);
    }

    private sealed class StubEvidenceReader : IEvidenceReader
    {
        public Task<EvidenceContent> ReadAsync(
            string tenantId, Guid engagementId, Guid evidenceId,
            EvidenceDirection direction, CancellationToken cancellationToken = default) =>
            Task.FromResult(new EvidenceContent(
                evidenceId, engagementId, direction,
                direction == EvidenceDirection.Request ? "request body" : "super-secret response",
                direction == EvidenceDirection.Request ? new string('b', 64) : new string('c', 64),
                direction == EvidenceDirection.Request ? 10 : 20,
                EvidenceCaptureStatus.Complete));
    }

    private sealed class EmptyGraphRepository : IGraphRepository
    {
        public Task<Asset> AddAssetAsync(Asset asset, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<AssetEdge> AddAssetEdgeAsync(AssetEdge edge, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<ExplorationNode> UpsertNodeAsync(
            ExplorationNode node, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<ExplorationEdge> AddExplorationEdgeAsync(
            ExplorationEdge edge, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<ExplorationAnchor> AddAnchorAsync(
            ExplorationAnchor anchor, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<GraphSnapshot> GetSnapshotAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GraphSnapshot([], [], [], [], []));
    }

    private sealed class InMemoryRetentionStore : IRetentionStore
    {
        private readonly List<LegalHold> _holds = [];

        public Task<RetentionPolicy?> FindPolicyAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<RetentionPolicy?>(null);

        public Task SavePolicyAsync(
            string tenantId, RetentionPolicy policy, DateTimeOffset updatedAtUtc,
            string updatedBy, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<LegalHold>> ListHoldsAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LegalHold>>(
                _holds.Where(hold => hold.TenantId == tenantId).ToArray());

        public Task AddHoldAsync(LegalHold hold, CancellationToken cancellationToken = default)
        {
            _holds.Add(hold);
            return Task.CompletedTask;
        }

        public Task SaveHoldAsync(LegalHold hold, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> DeleteEvidenceAsync(
            string tenantId, DateTimeOffset cutoff, IReadOnlySet<Guid> excluded,
            CancellationToken cancellationToken = default) => Task.FromResult(0);

        public Task<int> DeleteFindingsAsync(
            string tenantId, DateTimeOffset cutoff, IReadOnlySet<Guid> excluded,
            CancellationToken cancellationToken = default) => Task.FromResult(0);

        public Task<int> DeleteEngagementsAsync(
            string tenantId, DateTimeOffset cutoff, IReadOnlySet<Guid> excluded,
            CancellationToken cancellationToken = default) => Task.FromResult(0);
    }

    private sealed class InMemoryArchiveRecordRepository : IArchiveRecordRepository
    {
        public List<EngagementArchive> Items { get; } = [];

        public Task AddAsync(EngagementArchive archive, CancellationToken cancellationToken = default)
        {
            Items.Add(archive);
            return Task.CompletedTask;
        }

        public Task<EngagementArchive?> FindAsync(
            string tenantId, Guid archiveId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.FirstOrDefault(
                item => item.TenantId == tenantId && item.Id == archiveId));

        public Task<IReadOnlyList<EngagementArchive>> ListAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EngagementArchive>>(
                Items.Where(item => item.TenantId == tenantId).ToArray());

        public Task SaveAsync(EngagementArchive archive, CancellationToken cancellationToken = default)
        {
            var index = Items.FindIndex(
                item => item.TenantId == archive.TenantId && item.Id == archive.Id);
            if (index >= 0)
            {
                Items[index] = archive;
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FailingArchiveStore(IArchiveStore inner) : IArchiveStore
    {
        public bool Fail { get; set; }

        public Task<string> WriteAsync(
            string tenantId, Guid archiveId, byte[] ciphertext,
            CancellationToken cancellationToken = default) =>
            Fail
                ? throw new InvalidOperationException("storage unavailable")
                : inner.WriteAsync(tenantId, archiveId, ciphertext, cancellationToken);

        public Task<byte[]> ReadAsync(
            string tenantId, string storagePath,
            CancellationToken cancellationToken = default) =>
            inner.ReadAsync(tenantId, storagePath, cancellationToken);

        public Task DeleteAsync(string storagePath, CancellationToken cancellationToken = default) =>
            inner.DeleteAsync(storagePath, cancellationToken);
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