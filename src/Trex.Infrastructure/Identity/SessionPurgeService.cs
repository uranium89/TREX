using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Trex.Application.Identity;
using Trex.Application.Time;

namespace Trex.Infrastructure.Identity;

/// <summary>
/// Periodically removes expired and idle authentication sessions so the session table
/// does not grow without bound.
/// </summary>
public sealed partial class SessionPurgeService(
    IServiceScopeFactory scopeFactory,
    SessionOptions options,
    IClock clock,
    ILogger<SessionPurgeService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Purged {Count} expired or idle authentication sessions.")]
    private static partial void LogPurged(ILogger logger, int count);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "Authentication session purge failed.")]
    private static partial void LogFailed(ILogger logger, Exception exception);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<IAuthSessionStore>();
                var now = clock.UtcNow;
                var purged = await store
                    .PurgeAsync(now, now - options.IdleTimeout, stoppingToken)
                    .ConfigureAwait(false);
                if (purged > 0)
                {
                    LogPurged(logger, purged);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                LogFailed(logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}