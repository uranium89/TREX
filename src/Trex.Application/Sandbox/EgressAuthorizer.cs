using System.Net;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Scope;
using Trex.Application.Time;
using Trex.Domain.Audit;

namespace Trex.Application.Sandbox;

/// <summary>
/// Default-deny egress authorization. Engagement destinations are evaluated by the scope
/// engine against the current approved RoE; only exact, operator-configured model endpoints
/// bypass scope. DNS is resolved at decision time and the resolved set is returned so the
/// proxy connects to an authorized address rather than re-resolving.
/// </summary>
public sealed class EgressAuthorizer : IEgressAuthorizer
{
    private static readonly ActorContext ProxyActor = new("egress-proxy", AuditActorCategory.System);

    private readonly ScopeEvaluator _scope;
    private readonly IScopeResolver _resolver;
    private readonly ModelEndpointOptions _modelEndpoints;
    private readonly AuditService _audit;
    private readonly IClock _clock;

    public EgressAuthorizer(
        ScopeEvaluator scope,
        IScopeResolver resolver,
        ModelEndpointOptions modelEndpoints,
        AuditService audit,
        IClock clock)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _modelEndpoints = modelEndpoints ?? throw new ArgumentNullException(nameof(modelEndpoints));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<EgressAuthorization> AuthorizeAsync(
        string tenantId,
        Guid engagementId,
        string host,
        int port,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(host, nameof(host));
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId, nameof(correlationId));
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);

        var normalizedHost = host.Trim();
        if (_modelEndpoints.IsConfigured(normalizedHost, port))
        {
            return await AuthorizeModelEndpointAsync(
                tenantId,
                engagementId,
                normalizedHost,
                port,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        var decision = await _scope
            .EvaluateAsync(
                tenantId,
                engagementId,
                normalizedHost,
                port,
                ProxyActor,
                correlationId,
                cancellationToken)
            .ConfigureAwait(false);

        if (!decision.IsAllowed)
        {
            return EgressAuthorization.Deny(
                "scope",
                normalizedHost,
                port,
                decision.Reason,
                decision.RoeReference);
        }

        var addresses = decision.ResolvedAddresses
            .Select(IPAddress.Parse)
            .ToArray();

        return EgressAuthorization.Allow(
            "scope",
            normalizedHost,
            port,
            addresses,
            decision.Reason,
            decision.RoeReference);
    }

    private async Task<EgressAuthorization> AuthorizeModelEndpointAsync(
        string tenantId,
        Guid engagementId,
        string host,
        int port,
        string correlationId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<IPAddress> addresses;
        try
        {
            addresses = await _resolver.ResolveAsync(host, cancellationToken).ConfigureAwait(false);
        }
        catch (ScopeResolutionException exception)
        {
            return await DenyModelEndpointAsync(
                tenantId,
                engagementId,
                host,
                port,
                correlationId,
                $"Configured model endpoint could not be resolved: {exception.Message}",
                cancellationToken).ConfigureAwait(false);
        }

        var normalized = addresses
            .Select(Normalize)
            .Distinct()
            .OrderBy(address => address.ToString(), StringComparer.Ordinal)
            .ToArray();

        if (normalized.Length == 0)
        {
            return await DenyModelEndpointAsync(
                tenantId,
                engagementId,
                host,
                port,
                correlationId,
                "Configured model endpoint resolved to no addresses.",
                cancellationToken).ConfigureAwait(false);
        }

        await AuditAsync(
            tenantId,
            engagementId,
            "egress.model.allowed",
            $"Configured model endpoint '{host}:{port}' allowed. Resolved: {Describe(normalized)}.",
            correlationId,
            AuditOutcome.Allowed,
            cancellationToken).ConfigureAwait(false);

        return EgressAuthorization.Allow(
            "model",
            host,
            port,
            normalized,
            "Allowed as an explicitly configured model endpoint.",
            null);
    }

    private async Task<EgressAuthorization> DenyModelEndpointAsync(
        string tenantId,
        Guid engagementId,
        string host,
        int port,
        string correlationId,
        string reason,
        CancellationToken cancellationToken)
    {
        await AuditAsync(
            tenantId,
            engagementId,
            "egress.model.denied",
            $"Configured model endpoint '{host}:{port}' denied. {reason}",
            correlationId,
            AuditOutcome.Denied,
            cancellationToken).ConfigureAwait(false);

        return EgressAuthorization.Deny("model", host, port, reason);
    }

    private Task<AuditEntry> AuditAsync(
        string tenantId,
        Guid engagementId,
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
                ActorId = ProxyActor.Id,
                ActorCategory = ProxyActor.Category,
                Action = action,
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = outcome,
                Reason = reason
            },
            cancellationToken);

    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private static string Describe(IReadOnlyList<IPAddress> addresses) =>
        string.Join(", ", addresses.Take(4).Select(address => address.ToString()));
}