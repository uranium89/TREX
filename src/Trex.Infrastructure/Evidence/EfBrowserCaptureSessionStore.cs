using Microsoft.EntityFrameworkCore;

using Trex.Application.Evidence;
using Trex.Domain.Evidence;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Evidence;

public sealed class BrowserCaptureSessionRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public string TargetHost { get; set; } = string.Empty;
    public int TargetPort { get; set; }
    public BrowserCaptureState State { get; set; }
    public string StartedBy { get; set; } = string.Empty;
    public DateTimeOffset StartedAtUtc { get; set; }
    public string? StoppedBy { get; set; }
    public DateTimeOffset? StoppedAtUtc { get; set; }
    public string? StopReason { get; set; }
    public long Revision { get; set; }

    public static BrowserCaptureSessionRecord FromDomain(BrowserCaptureSession session) => new()
    {
        Id = session.Id,
        TenantId = session.TenantId,
        EngagementId = session.EngagementId,
        TargetHost = session.TargetHost,
        TargetPort = session.TargetPort,
        State = session.State,
        StartedBy = session.StartedBy,
        StartedAtUtc = session.StartedAtUtc,
        StoppedBy = session.StoppedBy,
        StoppedAtUtc = session.StoppedAtUtc,
        StopReason = session.StopReason,
        Revision = session.Revision
    };

    public BrowserCaptureSession ToDomain() => BrowserCaptureSession.Rehydrate(
        Id,
        TenantId,
        EngagementId,
        TargetHost,
        TargetPort,
        State,
        StartedBy,
        StartedAtUtc,
        StoppedBy,
        StoppedAtUtc,
        StopReason,
        Revision);
}

public sealed class EfBrowserCaptureSessionStore(TrexDbContext dbContext)
    : IBrowserCaptureSessionStore
{
    public async Task AddAsync(
        BrowserCaptureSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        dbContext.BrowserCaptureSessions.Add(BrowserCaptureSessionRecord.FromDomain(session));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<BrowserCaptureSession?> FindAsync(
        string tenantId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.BrowserCaptureSessions
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Id == sessionId,
                cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task<IReadOnlyList<BrowserCaptureSession>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.BrowserCaptureSessions
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId)
            .OrderByDescending(item => item.StartedAtUtc)
            .Take(100)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task<BrowserCaptureSession?> FindActiveAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.BrowserCaptureSessions
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId
                    && item.EngagementId == engagementId
                    && item.State == BrowserCaptureState.Active,
                cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task SaveAsync(
        BrowserCaptureSession session,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        var record = await dbContext.BrowserCaptureSessions
            .FirstOrDefaultAsync(
                item => item.TenantId == session.TenantId && item.Id == session.Id,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException("Capture session no longer exists.");
        if (record.Revision != expectedRevision)
        {
            throw new InvalidOperationException("Capture session was modified concurrently.");
        }

        record.State = session.State;
        record.StoppedBy = session.StoppedBy;
        record.StoppedAtUtc = session.StoppedAtUtc;
        record.StopReason = session.StopReason;
        record.Revision = session.Revision;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}