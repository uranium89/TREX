using System.Runtime.CompilerServices;

namespace Trex.Application.Llm;

/// <summary>
/// Reserves budget before a model call and reconciles provider usage afterward. Provider
/// failure still reconciles the reservation conservatively using the estimate; retries must
/// reserve again.
/// </summary>
public sealed class BudgetedLlmGateway
{
    private readonly LlmGateway _gateway;
    private readonly BudgetService _budgets;

    public BudgetedLlmGateway(LlmGateway gateway, BudgetService budgets)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _budgets = budgets ?? throw new ArgumentNullException(nameof(budgets));
    }

    public async Task<BudgetedLlmResponse> GetResponseAsync(
        LlmRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var workerId = request.WorkerId ?? "unscoped";
        var intentId = request.IntentId ?? "unscoped";
        var estimate = Math.Max(1, request.EstimatedOutputTokens);
        var decision = await _budgets
            .ReserveAsync(
                request.TenantId,
                request.EngagementId,
                workerId,
                intentId,
                estimate,
                cancellationToken)
            .ConfigureAwait(false);

        if (!decision.Allowed || decision.Reservation is null)
        {
            throw new LlmBudgetExceededException(decision);
        }

        try
        {
            var response = await _gateway
                .GetResponseAsync(request, cancellationToken)
                .ConfigureAwait(false);

            var actual = response.Usage.EffectiveTotal;
            var isEstimated = response.Usage.InputTokens is null
                && response.Usage.OutputTokens is null
                && response.Usage.TotalTokens is null;
            if (actual <= 0)
            {
                actual = estimate;
                isEstimated = true;
            }

            await _budgets.ReconcileAsync(
                request.TenantId,
                decision.Reservation.Id,
                actual,
                isEstimated,
                cancellationToken).ConfigureAwait(false);

            return new BudgetedLlmResponse(response, decision.Reservation, decision.WrapUpRequired);
        }
        catch (OperationCanceledException)
        {
            await ReconcileEstimateAsync(request, decision.Reservation, estimate, CancellationToken.None)
                .ConfigureAwait(false);
            throw;
        }
        catch
        {
            await ReconcileEstimateAsync(request, decision.Reservation, estimate, cancellationToken)
                .ConfigureAwait(false);
            throw;
        }
    }

    public async IAsyncEnumerable<LlmStreamUpdate> StreamAsync(
        LlmRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var workerId = request.WorkerId ?? "unscoped";
        var intentId = request.IntentId ?? "unscoped";
        var estimate = Math.Max(1, request.EstimatedOutputTokens);
        var decision = await _budgets
            .ReserveAsync(
                request.TenantId,
                request.EngagementId,
                workerId,
                intentId,
                estimate,
                cancellationToken)
            .ConfigureAwait(false);

        if (!decision.Allowed || decision.Reservation is null)
        {
            throw new LlmBudgetExceededException(decision);
        }

        var actual = 0L;
        var isEstimated = true;
        try
        {
            await foreach (var update in _gateway.StreamAsync(request, cancellationToken))
            {
                if (update.Usage is not null)
                {
                    actual = update.Usage.EffectiveTotal;
                    isEstimated = update.Usage.InputTokens is null
                        && update.Usage.OutputTokens is null
                        && update.Usage.TotalTokens is null;
                }

                yield return update;
            }
        }
        finally
        {
            if (actual <= 0)
            {
                actual = estimate;
                isEstimated = true;
            }

            await _budgets.ReconcileAsync(
                request.TenantId,
                decision.Reservation.Id,
                actual,
                isEstimated,
                CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task ReconcileEstimateAsync(
        LlmRequest request,
        BudgetReservation reservation,
        long estimate,
        CancellationToken cancellationToken)
    {
        await _budgets.ReconcileAsync(
            request.TenantId,
            reservation.Id,
            estimate,
            isEstimated: true,
            cancellationToken).ConfigureAwait(false);
    }
}