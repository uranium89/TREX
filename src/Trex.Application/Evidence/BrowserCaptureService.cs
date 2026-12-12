using System.Security.Cryptography;
using System.Text;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Identity;
using Trex.Application.Sandbox;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Evidence;
using Trex.Domain.Scope;

namespace Trex.Application.Evidence;

public sealed record BrowserCaptureOptions
{
    public int MaxBodyBytes { get; init; } = 64 * 1024;

    public BrowserCaptureOptions Validate()
    {
        if (MaxBodyBytes is < 1024 or > 8 * 1024 * 1024)
        {
            throw new InvalidOperationException(
                "Browser capture MaxBodyBytes must be between 1 KiB and 8 MiB.");
        }

        return this;
    }
}

public sealed record BrowserCaptureRequest(
    string Method,
    string Url,
    string Host,
    int Port,
    string RequestHeaders,
    string RequestBody,
    string RequestContentType,
    string ResponseHeaders,
    string ResponseBody,
    string ResponseContentType);

public sealed record BrowserCaptureResult(
    Guid SessionId,
    Guid EvidenceId,
    string EvidenceReference,
    bool Complete,
    bool Truncated,
    bool Omitted,
    string Summary);

public interface IBrowserCaptureSessionStore
{
    Task AddAsync(
        BrowserCaptureSession session,
        CancellationToken cancellationToken = default);

    Task<BrowserCaptureSession?> FindAsync(
        string tenantId,
        Guid sessionId,
        CancellationToken cancellationToken = default);

    Task<BrowserCaptureSession?> FindActiveAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);

    async Task<IReadOnlyList<BrowserCaptureSession>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default) =>
        await Task.FromResult<IReadOnlyList<BrowserCaptureSession>>([]).ConfigureAwait(false);

    Task SaveAsync(
        BrowserCaptureSession session,
        long expectedRevision,
        CancellationToken cancellationToken = default);
}

public sealed class BrowserCaptureDeniedException(string message) : Exception(message);

/// <summary>
/// Explicit, user-controlled capture of authenticated browser traffic. Start, each captured
/// request/response, and stop are authorized against the current scope and audited. Only the
/// session starter can capture; out-of-scope traffic is denied by the same egress authorizer
/// used by the proxy. Bodies are redacted, bounded, and binary content is omitted with a
/// verifiable marker rather than persisted.
/// </summary>
public sealed class BrowserCaptureService
{
    public static readonly Guid CaptureToolId =
        Guid.Parse("5e551000-0000-0000-0000-000000000054");

    private readonly IBrowserCaptureSessionStore _sessions;
    private readonly IEgressAuthorizer _egress;
    private readonly EvidenceCaptureService _evidence;
    private readonly AuditService _audit;
    private readonly IClock _clock;
    private readonly BrowserCaptureOptions _options;
    private readonly ITenantContext? _tenant;

    public BrowserCaptureService(
        IBrowserCaptureSessionStore sessions,
        IEgressAuthorizer egress,
        EvidenceCaptureService evidence,
        AuditService audit,
        IClock clock,
        BrowserCaptureOptions? options = null,
        ITenantContext? tenant = null)
    {
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _egress = egress ?? throw new ArgumentNullException(nameof(egress));
        _evidence = evidence ?? throw new ArgumentNullException(nameof(evidence));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _options = (options ?? new BrowserCaptureOptions()).Validate();
        _tenant = tenant;
    }

    public async Task<BrowserCaptureSession> StartAsync(
        string tenantId,
        Guid engagementId,
        string targetHost,
        int targetPort,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        TenantGuard.Ensure(_tenant, tenantId);

        await EnsureAuthorizedAsync(
            tenantId,
            engagementId,
            targetHost,
            targetPort,
            actor,
            correlationId,
            "browser.capture.start.denied",
            cancellationToken).ConfigureAwait(false);

        var active = await _sessions
            .FindActiveAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
        if (active is not null)
        {
            throw new BrowserCaptureDeniedException(
                "An active browser capture session already exists for this engagement.");
        }

        var now = _clock.UtcNow;
        var session = BrowserCaptureSession.Create(
            Guid.NewGuid(),
            tenantId,
            engagementId,
            targetHost,
            targetPort,
            actor.Id,
            now);
        await _sessions.AddAsync(session, cancellationToken).ConfigureAwait(false);
        await AuditAsync(
            tenantId,
            engagementId,
            actor,
            "browser.capture.started",
            $"Capture session {session.Id:D} started for {session.TargetHost}:{session.TargetPort}.",
            correlationId,
            AuditOutcome.Allowed,
            cancellationToken).ConfigureAwait(false);
        return session;
    }

    public async Task<BrowserCaptureResult> CaptureAsync(
        string tenantId,
        Guid sessionId,
        BrowserCaptureRequest request,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        TenantGuard.Ensure(_tenant, tenantId);

        var session = await LoadAsync(tenantId, sessionId, cancellationToken).ConfigureAwait(false);
        if (!session.IsActive)
        {
            await DenyAsync(
                session, actor, correlationId,
                "The capture session is not active.", cancellationToken).ConfigureAwait(false);
        }

        if (!string.Equals(actor.Id, session.StartedBy, StringComparison.Ordinal))
        {
            await DenyAsync(
                session, actor, correlationId,
                "Only the operator who started the session may capture.", cancellationToken)
                .ConfigureAwait(false);
        }

        if (!string.Equals(
                HostIdentity.Normalize(request.Host),
                HostIdentity.Normalize(session.TargetHost),
                StringComparison.Ordinal)
            || request.Port != session.TargetPort)
        {
            await DenyAsync(
                session, actor, correlationId,
                $"Request target {request.Host}:{request.Port} does not match the session target.",
                cancellationToken).ConfigureAwait(false);
        }

        await EnsureAuthorizedAsync(
            tenantId,
            session.EngagementId,
            request.Host,
            request.Port,
            actor,
            correlationId,
            "browser.capture.request.denied",
            cancellationToken).ConfigureAwait(false);

        var requestBody = PrepareBody(request.RequestBody, request.RequestContentType);
        var responseBody = PrepareBody(request.ResponseBody, request.ResponseContentType);
        var combinedRequest = $"{request.RequestHeaders}\n\n{requestBody.Content}";
        var combinedResponse = $"{request.ResponseHeaders}\n\n{responseBody.Content}";

        var outcome = await _evidence
            .CaptureAsync(
                new EvidenceCaptureInput(
                    tenantId,
                    session.EngagementId,
                    actor.Id,
                    CaptureToolId,
                    "browser.capture",
                    1,
                    "browser.capture",
                    correlationId,
                    session.TargetHost,
                    session.TargetPort,
                    combinedRequest,
                    combinedResponse,
                    "application/http",
                    IsError: false),
                cancellationToken)
            .ConfigureAwait(false);

        if (outcome.Status == EvidenceCaptureStatus.Failed)
        {
            await AuditAsync(
                tenantId,
                session.EngagementId,
                actor,
                "browser.capture.failed",
                $"Capture session {session.Id:D} failed: {outcome.Summary}",
                correlationId,
                AuditOutcome.Denied,
                cancellationToken).ConfigureAwait(false);
            throw new EvidenceCaptureException(outcome.Summary);
        }

        var truncated = requestBody.Truncated || responseBody.Truncated || outcome.Truncated;
        var omitted = requestBody.Omitted || responseBody.Omitted;
        await AuditAsync(
            tenantId,
            session.EngagementId,
            actor,
            "browser.capture.recorded",
            $"Capture session {session.Id:D} recorded {request.Method} {request.Url} as "
            + $"{outcome.Reference}; status={outcome.Status}; omitted={omitted}; truncated={truncated}.",
            correlationId,
            AuditOutcome.Allowed,
            cancellationToken).ConfigureAwait(false);

        return new BrowserCaptureResult(
            session.Id,
            outcome.EvidenceId,
            outcome.Reference,
            outcome.Complete && !omitted && !truncated,
            truncated,
            omitted,
            outcome.Summary);
    }

    public async Task<BrowserCaptureSession> StopAsync(
        string tenantId,
        Guid sessionId,
        ActorContext actor,
        string correlationId,
        string? reason = null,
        bool revoked = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var session = await LoadAsync(tenantId, sessionId, cancellationToken).ConfigureAwait(false);
        if (!session.IsActive)
        {
            throw new BrowserCaptureDeniedException("The capture session is not active.");
        }

        if (!string.Equals(actor.Id, session.StartedBy, StringComparison.Ordinal))
        {
            await DenyAsync(
                session, actor, correlationId,
                "Only the operator who started the session may stop it.", cancellationToken)
                .ConfigureAwait(false);
        }

        var expectedRevision = session.Revision;
        session.Stop(actor.Id, _clock.UtcNow, reason, revoked);
        await _sessions.SaveAsync(session, expectedRevision, cancellationToken).ConfigureAwait(false);
        await AuditAsync(
            tenantId,
            session.EngagementId,
            actor,
            revoked ? "browser.capture.revoked" : "browser.capture.stopped",
            $"Capture session {session.Id:D} {(revoked ? "revoked" : "stopped")}. {reason}".Trim(),
            correlationId,
            AuditOutcome.Allowed,
            cancellationToken).ConfigureAwait(false);
        return session;
    }

    public Task<BrowserCaptureSession?> GetAsync(
        string tenantId,
        Guid sessionId,
        CancellationToken cancellationToken = default) =>
        _sessions.FindAsync(tenantId, sessionId, cancellationToken);

    private async Task EnsureAuthorizedAsync(
        string tenantId,
        Guid engagementId,
        string host,
        int port,
        ActorContext actor,
        string correlationId,
        string deniedAction,
        CancellationToken cancellationToken)
    {
        var authorization = await _egress
            .AuthorizeAsync(tenantId, engagementId, host, port, correlationId, cancellationToken)
            .ConfigureAwait(false);
        if (!authorization.IsAllowed)
        {
            await AuditAsync(
                tenantId,
                engagementId,
                actor,
                deniedAction,
                $"Target {host}:{port} denied: {authorization.Reason}",
                correlationId,
                AuditOutcome.Denied,
                cancellationToken).ConfigureAwait(false);
            throw new BrowserCaptureDeniedException(
                $"Capture target {host}:{port} is not authorized: {authorization.Reason}");
        }
    }

    private async Task<BrowserCaptureSession> LoadAsync(
        string tenantId,
        Guid sessionId,
        CancellationToken cancellationToken) =>
        await _sessions.FindAsync(tenantId, sessionId, cancellationToken).ConfigureAwait(false)
        ?? throw new BrowserCaptureDeniedException("Capture session does not exist.");

    private async Task DenyAsync(
        BrowserCaptureSession session,
        ActorContext actor,
        string correlationId,
        string reason,
        CancellationToken cancellationToken)
    {
        await AuditAsync(
            session.TenantId,
            session.EngagementId,
            actor,
            "browser.capture.denied",
            $"Capture session {session.Id:D} denied: {reason}",
            correlationId,
            AuditOutcome.Denied,
            cancellationToken).ConfigureAwait(false);
        throw new BrowserCaptureDeniedException(reason);
    }

    private PreparedBody PrepareBody(string body, string contentType)
    {
        var content = body ?? string.Empty;
        if (!IsText(contentType))
        {
            var bytes = Encoding.UTF8.GetBytes(content);
            return new PreparedBody(
                $"[BINARY CONTENT OMITTED: {contentType}; {bytes.Length} bytes; "
                + $"sha256={Convert.ToHexStringLower(SHA256.HashData(bytes))}]",
                Truncated: false,
                Omitted: true);
        }

        var textBytes = Encoding.UTF8.GetBytes(content);
        if (textBytes.Length <= _options.MaxBodyBytes)
        {
            return new PreparedBody(content, Truncated: false, Omitted: false);
        }

        var length = _options.MaxBodyBytes;
        while (length > 0 && (textBytes[length] & 0b1100_0000) == 0b1000_0000)
        {
            length--;
        }

        return new PreparedBody(
            Encoding.UTF8.GetString(textBytes, 0, length) + "\n[TRUNCATED]",
            Truncated: true,
            Omitted: false);
    }

    private static bool IsText(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return true;
        }

        var value = contentType.ToLowerInvariant();
        return value.StartsWith("text/", StringComparison.Ordinal)
            || value.StartsWith("application/json", StringComparison.Ordinal)
            || value.StartsWith("application/xml", StringComparison.Ordinal)
            || value.StartsWith("application/javascript", StringComparison.Ordinal)
            || value.StartsWith("application/x-www-form-urlencoded", StringComparison.Ordinal)
            || value.StartsWith("application/graphql", StringComparison.Ordinal)
            || value.EndsWith("+json", StringComparison.Ordinal)
            || value.EndsWith("+xml", StringComparison.Ordinal);
    }

    private Task<AuditEntry> AuditAsync(
        string tenantId,
        Guid engagementId,
        ActorContext actor,
        string action,
        string reason,
        string correlationId,
        AuditOutcome outcome,
        CancellationToken cancellationToken) =>
        _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                EngagementId = engagementId.ToString("D"),
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = action,
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = outcome,
                Reason = reason
            },
            cancellationToken);

    private sealed record PreparedBody(string Content, bool Truncated, bool Omitted);
}