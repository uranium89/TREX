using Microsoft.EntityFrameworkCore;

using Trex.Domain.Evidence;
using Trex.Domain.Findings;
using Trex.Infrastructure.Findings;

namespace Trex.Infrastructure.Tests.Findings;

[Collection(PostgresTestGroup.Name)]
public sealed class FindingRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 17, 0, 0, TimeSpan.Zero);
    private const string Vector =
        "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N";

    [Fact]
    public async Task Findings_evidence_and_transitions_round_trip_with_concurrency()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var findingId = Guid.NewGuid();
        var engagementId = Guid.NewGuid();
        var evidenceId = Guid.NewGuid();
        var finding = Finding.Create(
            findingId,
            "tenant-a",
            engagementId,
            "Reflected input",
            "The target reflects unsanitized input.",
            Vector,
            7.5m,
            "CWE-79",
            "app.lab.example",
            443,
            FindingSourceKind.AgentProposal,
            "worker-1",
            "creator",
            Now);

        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            var repository = new EfFindingRepository(context);
            await repository.AddAsync(finding);
            await repository.AddTransitionAsync(finding.Transition(
                FindingTransitionKind.Created, FindingStatus.Proposed, "creator", Now));
        }

        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            var repository = new EfFindingRepository(context);
            var loaded = await repository.FindAsync("tenant-a", findingId);
            Assert.NotNull(loaded);
            Assert.Equal(FindingStatus.Proposed, loaded.Status);
            Assert.Equal(0, loaded.Revision);

            loaded.ReviewSeverity(Vector, 9.1m, "severity-reviewer", Now);
            await repository.SaveAsync(loaded, expectedRevision: 0);
            await repository.AddTransitionAsync(loaded.Transition(
                FindingTransitionKind.SeverityReviewed,
                FindingStatus.Proposed,
                "severity-reviewer",
                Now));

            loaded.Verify(
                new FindingEvidenceProof(
                    evidenceId,
                    EvidenceDirection.Response,
                    new string('a', 64),
                    "reflected input",
                    Now),
                "verifier",
                Now);

            await Assert.ThrowsAsync<FindingConcurrencyException>(
                () => repository.SaveAsync(loaded, expectedRevision: 0));

            await repository.SaveAsync(loaded, expectedRevision: 1);
            await repository.AddTransitionAsync(loaded.Transition(
                FindingTransitionKind.Verified,
                FindingStatus.Proposed,
                "verifier",
                Now,
                "quote matched",
                $"evidence:{evidenceId:D}"));
        }

        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            var repository = new EfFindingRepository(context);
            var verified = await repository.FindAsync("tenant-a", findingId);
            Assert.NotNull(verified);
            Assert.Equal(FindingStatus.Verified, verified.Status);
            Assert.Equal("verifier", verified.VerifiedBy);
            Assert.Equal(finding.OriginalClaim, verified.OriginalClaim);
            Assert.Single(verified.Evidence);
            Assert.Equal(evidenceId, verified.Evidence[0].EvidenceId);
            Assert.Equal(EvidenceDirection.Response, verified.Evidence[0].Direction);

            var transitions = await repository.ListTransitionsAsync("tenant-a", findingId);
            Assert.Equal(3, transitions.Count);

            Assert.Null(await repository.FindAsync("tenant-b", findingId));
            Assert.Single(await repository.ListForEngagementAsync("tenant-a", engagementId));
        }
    }

    [Fact]
    public async Task Retests_append_without_overwriting_original_evidence()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var finding = Finding.Create(
            Guid.NewGuid(), "tenant-a", Guid.NewGuid(), "Reflected input",
            "original claim", Vector, 7.5m, "CWE-79", "app.lab.example", 443,
            FindingSourceKind.AgentProposal, "worker-1", "creator", Now);
        finding.ReviewSeverity(Vector, 9.1m, "severity-reviewer", Now);
        var originalEvidence = Guid.NewGuid();
        finding.Verify(
            new FindingEvidenceProof(
                originalEvidence, EvidenceDirection.Response, new string('a', 64), "original evidence", Now),
            "verifier",
            Now);

        var retestEvidence = Guid.NewGuid();
        var retest = FindingRetest.Create(
            Guid.NewGuid(), "tenant-a", finding.Id, FindingRetestResult.StillReproducible,
            Now.AddHours(1), "roe-1:v1", "http-probe", 3, "operator-1", null,
            FindingEvidenceReference.Create(
                retestEvidence, EvidenceDirection.Response, new string('b', 64), "retest evidence"));

        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            var repository = new EfFindingRepository(context);
            await repository.AddAsync(finding);
            await repository.AddRetestAsync(retest);
        }

        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            var repository = new EfFindingRepository(context);
            var loaded = await repository.FindAsync("tenant-a", finding.Id);
            Assert.NotNull(loaded);
            Assert.Single(loaded.Evidence);
            Assert.Equal(originalEvidence, loaded.Evidence[0].EvidenceId);
            Assert.Equal("original claim", loaded.OriginalClaim);

            var retests = await repository.ListRetestsAsync("tenant-a", finding.Id);
            Assert.Single(retests);
            Assert.Equal(FindingRetestResult.StillReproducible, retests[0].Result);
            Assert.Equal(retestEvidence, retests[0].Evidence!.EvidenceId);
            Assert.Equal("roe-1:v1", retests[0].RoeReference);
        }
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }
}