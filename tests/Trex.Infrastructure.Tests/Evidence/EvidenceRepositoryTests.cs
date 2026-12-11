using Microsoft.EntityFrameworkCore;

using Trex.Application.Evidence;
using Trex.Domain.Evidence;
using Trex.Infrastructure.Evidence;

namespace Trex.Infrastructure.Tests.Evidence;

[Collection(PostgresTestGroup.Name)]
public sealed class EvidenceRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Evidence_and_encrypted_blobs_round_trip_with_tenant_isolation()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        var toolId = Guid.NewGuid();
        var recordId = Guid.NewGuid();
        var requestHash = new string('a', 64);
        var responseHash = new string('b', 64);

        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            var blobs = new EfEvidenceBlobStore(context);
            await blobs.AddAsync("tenant-a", new EvidenceBlob(
                requestHash, [1, 2, 3], "test-key", 3, Now));
            await blobs.AddAsync("tenant-a", new EvidenceBlob(
                responseHash, [4, 5, 6], "test-key", 3, Now));
            await blobs.AddAsync("tenant-a", new EvidenceBlob(
                requestHash, [9, 9, 9], "test-key", 3, Now));

            var repository = new EfEvidenceRepository(context);
            await repository.AddAsync(EvidenceRecord.Create(
                recordId,
                "tenant-a",
                engagementId,
                "worker-1",
                toolId,
                "http.get",
                1,
                "http.get",
                "corr-1",
                "app.lab.example",
                443,
                EvidenceCaptureStatus.Complete,
                failureReason: null,
                RequestReference(requestHash),
                ResponseReference(responseHash),
                ["test"],
                Now));
        }

        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            var repository = new EfEvidenceRepository(context);
            var record = await repository.FindAsync("tenant-a", recordId);

            Assert.NotNull(record);
            Assert.Equal(engagementId, record.EngagementId);
            Assert.Equal("worker-1", record.WorkerId);
            Assert.Equal("http.get", record.ActionName);
            Assert.Equal(EvidenceCaptureStatus.Complete, record.Status);
            Assert.Equal(requestHash, record.Request!.Sha256);
            Assert.Equal(responseHash, record.Response!.Sha256);
            Assert.Equal(["test"], record.Labels);

            Assert.Null(await repository.FindAsync("tenant-b", recordId));
            var list = await repository.ListForEngagementAsync("tenant-a", engagementId);
            Assert.Single(list);
        }

        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            var unchanged = await new EfEvidenceBlobStore(context).FindAsync("tenant-a", requestHash);
            Assert.NotNull(unchanged);
            Assert.Equal([1, 2, 3], unchanged.Ciphertext);
        }
    }

    private static EvidenceContentReference RequestReference(string hash) =>
        EvidenceContentReference.Create(
            "application/json", hash, 3, "test-key", EvidenceCaptureStatus.Complete);

    private static EvidenceContentReference ResponseReference(string hash) =>
        EvidenceContentReference.Create(
            "application/json", hash, 3, "test-key", EvidenceCaptureStatus.Complete);

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }
}