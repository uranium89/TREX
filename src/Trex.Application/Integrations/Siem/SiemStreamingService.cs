using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Audit;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Domain.Audit;

namespace Trex.Application.Integrations.Siem;

public enum SiemFormat
{
    Cef,
    Json
}

public sealed record SiemConfiguration(
    string TenantId,
    bool IsEnabled,
    SiemFormat Format,
    string Endpoint,
    string? TokenSecretName);

public interface ISiemConfigurationRepository
{
    Task<SiemConfiguration?> FindAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task SaveAsync(SiemConfiguration configuration, CancellationToken cancellationToken = default);
}

public sealed record SiemEvent(
    string EventId,
    string TenantId,
    string Action,
    string Outcome,
    DateTimeOffset OccurredAtUtc,
    string ActorId,
    string? EngagementId,
    string? Reason);

public sealed record SiemDeliveryResult(
    int Delivered,
    int Dropped,
    int Retries,
    DateTimeOffset DeliveredAtUtc);

public interface ISiemSink
{
    Task SendAsync(
        SiemConfiguration configuration,
        IReadOnlyList<SiemEvent> events,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Streams security-relevant audit events to a tenant SIEM. Delivery is bounded and
/// retryable, event ids/timestamps are stable, and only permitted fields are exported.
/// Audit retention is not bypassed; streaming is a copy.
/// </summary>
public sealed class SiemStreamingService
{
    private const int MaxAttempts = 3;
    private const int BatchSize = 500;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly AuditService _audit;
    private readonly ISiemConfigurationRepository _configuration;
    private readonly ISiemSink _sink;
    private readonly IAuthorizationService _authorization;
    private readonly IClock _clock;
    private readonly ITenantContext? _tenant;

    public SiemStreamingService(
        AuditService audit,
        ISiemConfigurationRepository configuration,
        ISiemSink sink,
        IAuthorizationService authorization,
        IClock clock,
        ITenantContext? tenant = null)
    {
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        _authorization = authorization ?? throw new ArgumentNullException(nameof(authorization));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _tenant = tenant;
    }

    public async Task<SiemDeliveryResult> StreamAsync(
        AuthenticatedUser user,
        string tenantId,
        DateTimeOffset? sinceUtc,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        _authorization.EnsureTenant(user, tenantId);
        _authorization.EnsurePermission(user, Capability.ManageIntegrations);
        TenantGuard.Ensure(_tenant, tenantId);

        var configuration = await _configuration.FindAsync(tenantId, cancellationToken)
            .ConfigureAwait(false);
        if (configuration is null || !configuration.IsEnabled)
        {
            return new SiemDeliveryResult(0, 0, 0, _clock.UtcNow);
        }

        var cutoff = sinceUtc ?? _clock.UtcNow.AddHours(-1);
        var entries = await _audit.ReadAsync(tenantId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var events = entries
            .Where(entry => entry.TenantId == tenantId && entry.OccurredAtUtc >= cutoff)
            .Select(ToEvent)
            .ToArray();
        if (events.Length == 0)
        {
            return new SiemDeliveryResult(0, 0, 0, _clock.UtcNow);
        }

        var delivered = 0;
        var dropped = 0;
        var retries = 0;
        foreach (var batch in events.Chunk(BatchSize))
        {
            var attempts = 0;
            while (true)
            {
                attempts++;
                try
                {
                    await _sink.SendAsync(configuration, batch, cancellationToken)
                        .ConfigureAwait(false);
                    delivered += batch.Length;
                    break;
                }
                catch (Exception exception) when (
                    exception is not OperationCanceledException && attempts < MaxAttempts)
                {
                    retries++;
                    await Task.Delay(TimeSpan.FromMilliseconds(50 * attempts), cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    dropped += batch.Length;
                    await AuditAsync(
                        tenantId, user, "siem.delivery.failed",
                        $"SIEM delivery failed after {attempts} attempts; dropped={batch.Length}.",
                        correlationId, AuditOutcome.Denied, cancellationToken).ConfigureAwait(false);
                    break;
                }
            }
        }

        await AuditAsync(
            tenantId, user, "siem.delivered",
            $"SIEM delivered={delivered}, dropped={dropped}, retries={retries}.",
            correlationId, dropped == 0 ? AuditOutcome.Allowed : AuditOutcome.Denied,
            cancellationToken).ConfigureAwait(false);
        return new SiemDeliveryResult(delivered, dropped, retries, _clock.UtcNow);
    }

    public static string FormatCef(SiemEvent value)
    {
        ArgumentNullException.ThrowIfNull(value);
        static string Escape(string text) => text
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal);
        return $"CEF:0|TREX|TREX|1.0|{Escape(value.Action)}|{Escape(value.Action)}|"
            + $"{(string.Equals(value.Outcome, "Allowed", StringComparison.Ordinal) ? 3 : 7)}|"
            + $"rt={value.OccurredAtUtc:O} suser={Escape(value.ActorId)} "
            + $"cs1={Escape(value.TenantId)} cs1Label=tenant "
            + $"cs2={Escape(value.EngagementId ?? string.Empty)} cs2Label=engagement "
            + $"externalId={Escape(value.EventId)} msg={Escape(value.Reason ?? string.Empty)}";
    }

    public static string FormatJson(SiemEvent value) =>
        JsonSerializer.Serialize(value, JsonOptions);

    private static SiemEvent ToEvent(AuditEntry entry) => new(
        $"{entry.TenantId}:{entry.Sequence}",
        entry.TenantId,
        entry.Action,
        entry.Outcome.ToString(),
        entry.OccurredAtUtc,
        entry.ActorId,
        entry.EngagementId,
        entry.Reason);

    private Task<AuditEntry> AuditAsync(
        string tenantId,
        AuthenticatedUser user,
        string action,
        string reason,
        string correlationId,
        AuditOutcome outcome,
        CancellationToken cancellationToken) =>
        _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                ActorId = user.Subject,
                ActorCategory = AuditActorCategory.Human,
                Action = action,
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = outcome,
                Reason = reason
            },
            cancellationToken);
}