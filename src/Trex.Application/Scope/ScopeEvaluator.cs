using System.Net;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Domain.Scope;

namespace Trex.Application.Scope;

/// <summary>
/// Deterministic default-deny scope evaluation against the current approved RoE. Every
/// decision is bound to the address set resolved at decision time and is written to audit
/// before it is returned. Audit failure fails closed.
/// </summary>
public sealed class ScopeEvaluator
{
    private readonly IRoeRepository _roeRepository;
    private readonly IScopeResolver _resolver;
    private readonly AuditService _audit;
    private readonly IClock _clock;
    private readonly ScopeEvaluationOptions _options;

    public ScopeEvaluator(
        IRoeRepository roeRepository,
        IScopeResolver resolver,
        AuditService audit,
        IClock clock,
        ScopeEvaluationOptions options)
    {
        _roeRepository = roeRepository ?? throw new ArgumentNullException(nameof(roeRepository));
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _options = (options ?? throw new ArgumentNullException(nameof(options))).Validate();
    }

    public async Task<ScopeDecision> EvaluateAsync(
        string tenantId,
        Guid engagementId,
        string host,
        int port,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var now = _clock.UtcNow;

        ScopeTarget? target = null;
        try
        {
            target = ScopeTarget.Create(host, port);
        }
        catch (ArgumentException exception)
        {
            var malformed = Deny(
                host,
                port,
                $"Malformed target representation: {exception.Message}",
                null,
                null,
                [],
                null,
                now);
            return await RecordAsync(malformed, tenantId, engagementId, actor, correlationId, cancellationToken).ConfigureAwait(false);
        }

        var roe = await _roeRepository
            .FindCurrentApprovedAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);

        if (roe is null)
        {
            return await RecordAsync(
                Deny(
                    host,
                    port,
                    "No approved Rules of Engagement is current for this engagement.",
                    target,
                    null,
                    [],
                    null,
                    now),
                tenantId,
                engagementId,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        if (!roe.IsValidAt(now))
        {
            return await RecordAsync(
                Deny(
                    host,
                    port,
                    $"Approved Rules of Engagement '{roe.AuthorizationReference}' is not valid at {now:O}.",
                    target,
                    null,
                    [],
                    roe.AuthorizationReference,
                    now),
                tenantId,
                engagementId,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<IPAddress> addresses;
        try
        {
            addresses = await _resolver.ResolveAsync(target.Host, cancellationToken).ConfigureAwait(false);
        }
        catch (ScopeResolutionException exception)
        {
            return await RecordAsync(
                Deny(
                    host,
                    port,
                    $"Target host could not be resolved: {exception.Message}",
                    target,
                    null,
                    [],
                    roe.AuthorizationReference,
                    now),
                tenantId,
                engagementId,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        var normalizedAddresses = addresses
            .Select(Normalize)
            .Distinct()
            .OrderBy(address => address.ToString(), StringComparer.Ordinal)
            .ToArray();

        if (normalizedAddresses.Length == 0)
        {
            return await RecordAsync(
                Deny(
                    host,
                    port,
                    "Target host resolved to no addresses.",
                    target,
                    null,
                    [],
                    roe.AuthorizationReference,
                    now),
                tenantId,
                engagementId,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        if (normalizedAddresses.Length > _options.MaxResolvedAddresses)
        {
            return await RecordAsync(
                Deny(
                    host,
                    port,
                    $"Target host resolved to more than {_options.MaxResolvedAddresses} addresses.",
                    target,
                    null,
                    [],
                    roe.AuthorizationReference,
                    now),
                tenantId,
                engagementId,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        var resolved = normalizedAddresses.Select(address => address.ToString()).ToArray();

        var denied = ScopeMatcher.Match(roe.DenyRules, target, normalizedAddresses);
        if (denied is not null)
        {
            return await RecordAsync(
                Deny(
                    host,
                    port,
                    $"Denied by denylist rule '{Describe(denied)}'.",
                    target,
                    denied,
                    resolved,
                    roe.AuthorizationReference,
                    now),
                tenantId,
                engagementId,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        var allowed = ScopeMatcher.Match(roe.AllowRules, target, normalizedAddresses);
        if (allowed is not null)
        {
            // A name-level allow must not authorize private/loopback addresses, and a
            // CIDR allow must not authorize addresses outside it: hand the egress
            // boundary only the addresses this decision actually covers.
            var allowedAddresses = normalizedAddresses
                .Where(address => IsAllowedAddress(roe, allowed, address))
                .ToArray();
            if (allowedAddresses.Length == 0)
            {
                return await RecordAsync(
                    Deny(
                        host,
                        port,
                        $"Allowlist rule '{Describe(allowed)}' matched the name but no resolved address is allowed.",
                        target,
                        allowed,
                        resolved,
                        roe.AuthorizationReference,
                        now),
                    tenantId,
                    engagementId,
                    actor,
                    correlationId,
                    cancellationToken).ConfigureAwait(false);
            }

            var filtered = normalizedAddresses.Length - allowedAddresses.Length;
            var reason = $"Allowed by allowlist rule '{Describe(allowed)}'."
                + (filtered > 0 ? $" {filtered} resolved address(es) filtered out." : string.Empty);
            var decision = ScopeDecision.Allow(
                target,
                reason,
                allowed,
                allowedAddresses.Select(address => address.ToString()).ToArray(),
                roe.AuthorizationReference,
                now,
                now.Add(_options.DecisionTtl));
            return await RecordAsync(
                decision,
                tenantId,
                engagementId,
                actor,
                correlationId,
                cancellationToken).ConfigureAwait(false);
        }

        return await RecordAsync(
            Deny(
                host,
                port,
                "Default deny: no allowlist rule matched the target and resolved address set.",
                target,
                null,
                resolved,
                roe.AuthorizationReference,
                now),
            tenantId,
            engagementId,
            actor,
            correlationId,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// One resolved address is allowed when the matched rule names it, when it is public
    /// and the matched rule is name-level, or when an explicit IP/CIDR allow rule names it.
    /// </summary>
    private static bool IsAllowedAddress(
        RulesOfEngagement roe,
        ScopeRule matchedRule,
        IPAddress address)
    {
        var normalized = HostIdentity.NormalizeAddress(address);
        if (AddressNamedBy(matchedRule, normalized))
        {
            return true;
        }

        if (matchedRule.TargetType is ScopeTargetType.Domain or ScopeTargetType.WildcardDomain
            && PublicAddress.IsPubliclyRoutable(normalized))
        {
            return true;
        }

        return roe.AllowRules.Any(rule =>
            rule.TargetType is ScopeTargetType.IpAddress or ScopeTargetType.Cidr
            && AddressNamedBy(rule, normalized));
    }

    private static bool AddressNamedBy(ScopeRule rule, IPAddress address) =>
        rule.TargetType switch
        {
            ScopeTargetType.IpAddress =>
                IPAddress.TryParse(rule.Pattern, out var named)
                && HostIdentity.NormalizeAddress(named).Equals(address),
            ScopeTargetType.Cidr =>
                IPNetwork.TryParse(rule.Pattern, out var network)
                && network.BaseAddress.AddressFamily == address.AddressFamily
                && network.Contains(address),
            _ => false
        };

    private async Task<ScopeDecision> RecordAsync(
        ScopeDecision decision,
        string tenantId,
        Guid engagementId,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var addresses = decision.ResolvedAddresses.Count == 0
            ? "none"
            : string.Join(", ", decision.ResolvedAddresses.Take(3));

        await _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                EngagementId = engagementId.ToString("D"),
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = "scope.evaluated",
                OccurredAtUtc = decision.EvaluatedAtUtc,
                CorrelationId = correlationId,
                Outcome = decision.IsAllowed ? AuditOutcome.Allowed : AuditOutcome.Denied,
                Reason = $"Target '{decision.RequestedHost}:{decision.RequestedPort}' "
                    + $"{(decision.IsAllowed ? "allowed" : "denied")}. {decision.Reason} "
                    + $"Resolved: {addresses}."
            },
            cancellationToken).ConfigureAwait(false);

        return decision;
    }

    private ScopeDecision Deny(
        string host,
        int port,
        string reason,
        ScopeTarget? target,
        ScopeRule? matchedRule,
        IReadOnlyList<string> resolvedAddresses,
        string? roeReference,
        DateTimeOffset now) =>
        ScopeDecision.Deny(
            host.Trim(),
            port,
            reason,
            target,
            matchedRule,
            resolvedAddresses,
            roeReference,
            now,
            now.Add(_options.DecisionTtl));

    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private static string Describe(ScopeRule rule) =>
        rule.Ports is null ? rule.Pattern : $"{rule.Pattern} ports {rule.Ports.Value}";
}