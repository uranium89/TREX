namespace Trex.Domain.Evidence;

public enum BrowserCaptureState
{
    Active,
    Stopped,
    Revoked
}

/// <summary>
/// One explicit, user-started authenticated browser capture bound to an engagement and one
/// approved target. Capture is only possible while the session is active and by its starter.
/// </summary>
public sealed class BrowserCaptureSession
{
    private BrowserCaptureSession(
        Guid id,
        string tenantId,
        Guid engagementId,
        string targetHost,
        int targetPort,
        BrowserCaptureState state,
        string startedBy,
        DateTimeOffset startedAtUtc,
        string? stoppedBy,
        DateTimeOffset? stoppedAtUtc,
        string? stopReason,
        long revision)
    {
        Id = id;
        TenantId = tenantId;
        EngagementId = engagementId;
        TargetHost = targetHost;
        TargetPort = targetPort;
        State = state;
        StartedBy = startedBy;
        StartedAtUtc = startedAtUtc;
        StoppedBy = stoppedBy;
        StoppedAtUtc = stoppedAtUtc;
        StopReason = stopReason;
        Revision = revision;
    }

    public Guid Id { get; }

    public string TenantId { get; }

    public Guid EngagementId { get; }

    public string TargetHost { get; }

    public int TargetPort { get; }

    public BrowserCaptureState State { get; private set; }

    public string StartedBy { get; }

    public DateTimeOffset StartedAtUtc { get; }

    public string? StoppedBy { get; private set; }

    public DateTimeOffset? StoppedAtUtc { get; private set; }

    public string? StopReason { get; private set; }

    public long Revision { get; private set; }

    public bool IsActive => State == BrowserCaptureState.Active;

    public static BrowserCaptureSession Create(
        Guid id,
        string tenantId,
        Guid engagementId,
        string targetHost,
        int targetPort,
        string startedBy,
        DateTimeOffset startedAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(targetHost, nameof(targetHost));
        ArgumentException.ThrowIfNullOrWhiteSpace(startedBy, nameof(startedBy));
        if (engagementId == Guid.Empty)
        {
            throw new ArgumentException("A capture session requires an engagement id.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(targetPort, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(targetPort, 65535);

        return new BrowserCaptureSession(
            id,
            tenantId.Trim(),
            engagementId,
            targetHost.Trim(),
            targetPort,
            BrowserCaptureState.Active,
            startedBy.Trim(),
            startedAtUtc.ToUniversalTime(),
            null,
            null,
            null,
            0);
    }

    public void Stop(
        string actorId,
        DateTimeOffset stoppedAtUtc,
        string? reason,
        bool revoked)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId, nameof(actorId));
        if (!IsActive)
        {
            throw new InvalidOperationException("The capture session is not active.");
        }

        State = revoked ? BrowserCaptureState.Revoked : BrowserCaptureState.Stopped;
        StoppedBy = actorId.Trim();
        StoppedAtUtc = stoppedAtUtc.ToUniversalTime();
        StopReason = reason;
        Revision++;
    }

    public static BrowserCaptureSession Rehydrate(
        Guid id,
        string tenantId,
        Guid engagementId,
        string targetHost,
        int targetPort,
        BrowserCaptureState state,
        string startedBy,
        DateTimeOffset startedAtUtc,
        string? stoppedBy,
        DateTimeOffset? stoppedAtUtc,
        string? stopReason,
        long revision) =>
        new(
            id,
            tenantId,
            engagementId,
            targetHost,
            targetPort,
            state,
            startedBy,
            startedAtUtc.ToUniversalTime(),
            stoppedBy,
            stoppedAtUtc?.ToUniversalTime(),
            stopReason,
            revision);
}