using System.Collections.Concurrent;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Trex.Application.Agent;
using Trex.Application.Engagements;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Agent;

/// <summary>
/// Opt-in background loop that advances Running engagements. It is disabled by default so
/// fail-closed deployments and existing test suites are unaffected. Every engagement runs in
/// its own DI scope under a per-engagement lock; a stop/cancellation token is honoured between
/// and during cycles.
/// </summary>
public sealed class EngagementRunnerHostedService : BackgroundService
{
    private static readonly Action<ILogger, Exception?> LogPollFailed =
        LoggerMessage.Define(
            LogLevel.Error,
            new EventId(1, "RunnerPollFailed"),
            "Engagement runner poll failed.");

    private static readonly Action<ILogger, Guid, Exception?> LogCycleFailed =
        LoggerMessage.Define<Guid>(
            LogLevel.Error,
            new EventId(2, "RunnerCycleFailed"),
            "Runner cycle failed for engagement {EngagementId}.");

    private readonly IServiceScopeFactory _scopes;
    private readonly AssessmentRunnerOptions _options;
    private readonly ILogger<EngagementRunnerHostedService> _logger;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();

    public EngagementRunnerHostedService(
        IServiceScopeFactory scopes,
        AssessmentRunnerOptions options,
        ILogger<EngagementRunnerHostedService> logger)
    {
        _scopes = scopes ?? throw new ArgumentNullException(nameof(scopes));
        _options = (options ?? throw new ArgumentNullException(nameof(options))).Validate();
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.PollIntervalSeconds));
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await RunOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                LogPollFailed(_logger, exception);
            }
        }
    }

    internal async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        List<(string TenantId, Guid EngagementId)> running;
        await using (var scope = _scopes.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<TrexDbContext>();
            running = (await dbContext.Engagements
                    .AsNoTracking()
                    .Where(item => item.State == EngagementState.Running)
                    .OrderBy(item => item.UpdatedAtUtc)
                    .Take(100)
                    .Select(item => new { item.TenantId, item.Id })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .Select(item => (item.TenantId, item.Id))
                .ToList();
        }

        foreach (var (tenantId, engagementId) in running)
        {
            var gate = _locks.GetOrAdd(engagementId, _ => new SemaphoreSlim(1, 1));
            if (!await gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var coordinator = scope.ServiceProvider
                    .GetRequiredService<EngagementRunnerCoordinator>();
                var actor = new ActorContext("assessment-runner", AuditActorCategory.System);
                await coordinator
                    .RunCycleAsync(
                        tenantId,
                        engagementId,
                        actor,
                        Guid.NewGuid().ToString("N"),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                LogCycleFailed(_logger, engagementId, exception);
            }
            finally
            {
                gate.Release();
            }
        }
    }
}