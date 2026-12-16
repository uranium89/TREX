using System.Text.Json;

using Trex.Application.Engagements;
using Trex.Application.Export;
using Trex.Application.Findings;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Domain.Engagements;
using Trex.Domain.Evidence;
using Trex.Domain.Findings;

using Trex.Domain.Identity;
namespace Trex.Infrastructure.Tests.Export;

public sealed class FindingExportServiceTests
{
    private static readonly Guid EngagementId = Guid.Parse("90909090-9090-9090-9090-909090909090");
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 2, 0, 0, TimeSpan.Zero);
    private static readonly AuthenticatedUser Admin =
        AuthenticatedUser.Create("admin-1", "tenant-a", [TrexRole.Admin]);

    [Fact]
    public async Task Json_export_preserves_status_and_does_not_mark_proposed_as_verified()
    {
        var service = CreateService();

        var document = await service.ExportJsonAsync(Admin, "tenant-a", EngagementId);
        using var json = JsonDocument.Parse(document.Content);

        Assert.Equal(FindingExportService.JsonSchemaVersion,
            json.RootElement.GetProperty("schemaVersion").GetString());
        var findings = json.RootElement.GetProperty("findings");
        Assert.Equal(2, findings.GetArrayLength());
        var verified = findings.EnumerateArray().Single(item =>
            item.GetProperty("status").GetString() == "Verified");
        var proposed = findings.EnumerateArray().Single(item =>
            item.GetProperty("status").GetString() == "Proposed");
        Assert.True(verified.GetProperty("verified").GetBoolean());
        Assert.False(proposed.GetProperty("verified").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(
            verified.GetProperty("evidenceReferences")[0].GetString()));
    }

    [Fact]
    public async Task Sarif_export_is_2_1_0_with_safe_levels()
    {
        var service = CreateService();

        var document = await service.ExportSarifAsync(Admin, "tenant-a", EngagementId);
        using var json = JsonDocument.Parse(document.Content);

        Assert.Equal("2.1.0", json.RootElement.GetProperty("version").GetString());
        var results = json.RootElement
            .GetProperty("runs")[0]
            .GetProperty("results");
        Assert.Equal(2, results.GetArrayLength());
        var proposed = results.EnumerateArray().Single(item =>
            item.GetProperty("properties").GetProperty("status").GetString() == "Proposed");
        Assert.Equal("note", proposed.GetProperty("level").GetString());
        Assert.False(proposed.GetProperty("properties").GetProperty("verified").GetBoolean());
    }

    [Fact]
    public async Task Cross_tenant_export_is_denied()
    {
        var service = CreateService();
        var other = AuthenticatedUser.Create("admin-2", "tenant-b", [TrexRole.Admin]);

        await Assert.ThrowsAsync<AuthorizationDeniedException>(
            () => service.ExportJsonAsync(other, "tenant-a", EngagementId));
    }

    [Fact]
    public async Task Export_for_an_engagement_outside_the_tenant_is_not_found()
    {
        var service = CreateService();

        await Assert.ThrowsAsync<EngagementNotFoundException>(
            () => service.ExportJsonAsync(Admin, "tenant-a", Guid.NewGuid()));
    }

    [Fact]
    public void OpenApi_document_is_valid_json_and_documents_the_export()
    {
        using var document = JsonDocument.Parse(ExportOpenApi.Json);
        Assert.Equal("3.0.3", document.RootElement.GetProperty("openapi").GetString());
        Assert.True(document.RootElement.GetProperty("paths")
            .TryGetProperty("/api/export/findings/{engagementId}", out _));
    }

    private static FindingExportService CreateService() =>
        new(new FakeFindingRepository(), new FakeEngagementRepository(),
            new RbacAuthorizationService(), new FixedClock());

    private sealed class FakeEngagementRepository : IEngagementRepository
    {
        public Task<Engagement?> FindAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<Engagement?>(
                tenantId == "tenant-a" && engagementId == EngagementId
                    ? Engagement.Rehydrate(
                        tenantId, engagementId, "lab", EngagementState.Running, Now, Now, "human-1", 0)
                    : null);

        public Task<IReadOnlyList<Engagement>> ListAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Engagement>>([]);

        public Task AddAsync(Engagement engagement, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SaveAsync(
            Engagement engagement, long expectedVersion, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakeFindingRepository : IFindingRepository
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
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default)
        {
            var verified = Finding.Create(
                Guid.NewGuid(), tenantId, engagementId, "Verified issue", "verified summary",
                "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N",
                9.1m, "CWE-79", "app.lab.example", 443,
                FindingSourceKind.AgentProposal, "worker-1", "creator", Now);
            verified.ReviewSeverity(
                "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N",
                9.1m, "reviewer", Now);
            verified.Verify(
                new FindingEvidenceProof(
                    Guid.NewGuid(), EvidenceDirection.Response, new string('a', 64), "evidence quote", Now),
                "verifier", Now);
            var proposed = Finding.Create(
                Guid.NewGuid(), tenantId, engagementId, "Hypothesis", "maybe",
                "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N",
                4.0m, null, "app.lab.example", 443,
                FindingSourceKind.AgentProposal, "worker-1", "creator", Now);
            return Task.FromResult<IReadOnlyList<Finding>>([verified, proposed]);
        }

        public Task<IReadOnlyList<FindingTransition>> ListTransitionsAsync(
            string tenantId, Guid findingId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FindingTransition>>([]);

        public Task AddRetestAsync(
            FindingRetest retest, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<FindingRetest>> ListRetestsAsync(
            string tenantId, Guid findingId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FindingRetest>>([]);
    }
}