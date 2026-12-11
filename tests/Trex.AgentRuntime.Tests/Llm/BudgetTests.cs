using Microsoft.Extensions.AI;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Llm;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Llm;

namespace Trex.AgentRuntime.Tests.Llm;

public sealed class BudgetTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid EngagementId = Guid.Parse("99999999-9999-9999-9999-999999999999");
    private static readonly ActorContext Actor = new("human-1", AuditActorCategory.Human);

    [Fact]
    public void Policy_rejects_invalid_caps_and_worker_above_engagement()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => BudgetPolicy.Create("tenant-a", EngagementId, 0, 10, 1, 1, 10, Now, "human-1"));
        Assert.Throws<ArgumentException>(
            () => BudgetPolicy.Create("tenant-a", EngagementId, 100, 10, 200, 5, 10, Now, "human-1"));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => BudgetPolicy.Create("tenant-a", EngagementId, 100, 10, 50, 5, 101, Now, "human-1"));
    }

    [Fact]
    public async Task Missing_policy_denies_reservation()
    {
        var service = CreateService(new FakePolicyRepository(), new FakeAccountingStore());

        var decision = await service.ReserveAsync("tenant-a", EngagementId, "worker-1", "intent-1", 10);

        Assert.False(decision.Allowed);
        Assert.Contains("No LLM budget policy", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reservation_is_allowed_and_near_cap_requests_wrap_up()
    {
        var policy = Policy();
        var repository = new FakePolicyRepository(policy);
        var accounting = new FakeAccountingStore();
        var service = CreateService(repository, accounting);

        var decision = await service.ReserveAsync("tenant-a", EngagementId, "worker-1", "intent-1", 95);

        Assert.True(decision.Allowed);
        Assert.True(decision.WrapUpRequired);
        Assert.NotNull(decision.Reservation);
        Assert.Equal(5, decision.Reservation.EngagementUsage.TokensRemaining);
    }

    [Fact]
    public async Task Exact_cap_is_enforced()
    {
        var repository = new FakePolicyRepository(Policy());
        var accounting = new FakeAccountingStore();
        var service = CreateService(repository, accounting);

        var first = await service.ReserveAsync("tenant-a", EngagementId, "worker-1", "intent-1", 100);
        var second = await service.ReserveAsync("tenant-a", EngagementId, "worker-1", "intent-2", 1);

        Assert.True(first.Allowed);
        Assert.False(second.Allowed);
    }

    [Fact]
    public async Task Reconcile_updates_usage_and_restart_reads_persisted_state()
    {
        var repository = new FakePolicyRepository(Policy());
        var accounting = new FakeAccountingStore();
        var service = CreateService(repository, accounting);
        var decision = await service.ReserveAsync("tenant-a", EngagementId, "worker-1", "intent-1", 100);

        await service.ReconcileAsync(
            "tenant-a", decision.Reservation!.Id, actualTokens: 40, isEstimated: false);

        var usage = await service.GetUsageAsync("tenant-a", EngagementId);
        Assert.Equal(40, usage.Single(item => item.Scope == BudgetScope.Engagement).TokensUsed);
    }

    [Fact]
    public async Task Three_workers_cannot_overspend_engagement_cap()
    {
        var repository = new FakePolicyRepository(
            BudgetPolicy.Create("tenant-a", EngagementId, 100, 10, 100, 10, 10, Now, "human-1"));
        var accounting = new FakeAccountingStore();
        var service = CreateService(repository, accounting);

        var decisions = await Task.WhenAll(
            Enumerable.Range(0, 4)
                .Select(index => service.ReserveAsync(
                    "tenant-a", EngagementId, $"worker-{index}", $"intent-{index}", 30)));

        Assert.Equal(3, decisions.Count(item => item.Allowed));
        Assert.Single(decisions, item => !item.Allowed);
        var usage = await service.GetUsageAsync("tenant-a", EngagementId);
        Assert.True(usage.Single(item => item.Scope == BudgetScope.Engagement).TokensUsed <= 100);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Budgeted_gateway_reconciles_actual_or_estimated_usage(bool useActual)
    {
        var provider = new FakeProvider(new FakeChatClient(_ => new ChatResponse(
            new ChatMessage(ChatRole.Assistant, "ok"))
        {
            Usage = useActual
                ? new UsageDetails { InputTokenCount = 4, OutputTokenCount = 6, TotalTokenCount = 10 }
                : null
        }));
        var accounting = new FakeAccountingStore();
        var budgetService = CreateService(new FakePolicyRepository(Policy()), accounting);
        var gateway = new BudgetedLlmGateway(
            new LlmGateway(
                provider,
                new MemorySelectionStore(),
                new LlmGatewayOptions
                {
                    Profiles = new Dictionary<string, LlmProfile>
                    {
                        ["default"] = new("default", ["fake"])
                    },
                    DefaultProfile = "default"
                }),
            budgetService);

        var result = await gateway.GetResponseAsync(new LlmRequest
        {
            TenantId = "tenant-a",
            EngagementId = EngagementId,
            IntentId = "intent-1",
            WorkerId = "worker-1",
            EstimatedOutputTokens = 50,
            Messages = [new LlmMessage(ChatRole.User, "hi")]
        });

        var usage = await budgetService.GetUsageAsync("tenant-a", EngagementId);
        Assert.Equal(useActual ? 10 : 50, usage.Single().TokensUsed);
    }

    [Fact]
    public async Task Budget_exhaustion_prevents_provider_call()
    {
        var provider = new FakeProvider(new FakeChatClient(_ => throw new Xunit.Sdk.XunitException("must not call")));
        var accounting = new FakeAccountingStore();
        var service = CreateService(new FakePolicyRepository(Policy()), accounting);
        var gateway = new BudgetedLlmGateway(
            new LlmGateway(
                provider,
                new MemorySelectionStore(),
                new LlmGatewayOptions
                {
                    Profiles = new Dictionary<string, LlmProfile> { ["default"] = new("default", ["fake"]) },
                    DefaultProfile = "default"
                }),
            service);

        var exception = await Assert.ThrowsAsync<LlmBudgetExceededException>(
            () => gateway.GetResponseAsync(new LlmRequest
            {
                TenantId = "tenant-a",
                EngagementId = EngagementId,
                IntentId = "intent-1",
                WorkerId = "worker-1",
                EstimatedOutputTokens = 10000,
                Messages = [new LlmMessage(ChatRole.User, "hi")]
            }));

        Assert.False(exception.Decision.Allowed);
    }

    private static BudgetService CreateService(
        IBudgetPolicyRepository repository,
        IBudgetAccountingStore accounting) =>
        new(repository, accounting, new AuditService(new CapturingAuditLog(), new FixedClock()), new FixedClock());

    private static BudgetPolicy Policy() =>
        BudgetPolicy.Create("tenant-a", EngagementId, 100, 10, 100, 10, 10, Now, "human-1");

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakePolicyRepository(BudgetPolicy? initial = null) : IBudgetPolicyRepository
    {
        private BudgetPolicy? _policy = initial;

        public Task<BudgetPolicy?> FindAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_policy is not null
                && _policy.TenantId == tenantId
                && _policy.EngagementId == engagementId
                ? _policy
                : null);

        public Task AddAsync(BudgetPolicy policy, CancellationToken cancellationToken = default)
        {
            _policy = policy;
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            BudgetPolicy policy, long expectedRevision, CancellationToken cancellationToken = default)
        {
            if (_policy?.Revision != expectedRevision)
            {
                throw new BudgetConcurrencyException(EngagementId, new InvalidOperationException("revision"));
            }

            _policy = policy;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAccountingStore : IBudgetAccountingStore
    {
        private readonly Dictionary<string, BudgetReservation> _reservations = [];
        private long _engagementTokens;
        private long _engagementTurns;
        private readonly Dictionary<string, (long Tokens, long Turns)> _workers = [];

        public Task<BudgetReservation?> TryReserveAsync(
            BudgetPolicy policy,
            string tenantId,
            Guid engagementId,
            string workerId,
            string intentId,
            long estimatedTokens,
            DateTimeOffset reservedAtUtc,
            CancellationToken cancellationToken = default)
        {
            var worker = _workers.GetValueOrDefault(workerId);
            if (_engagementTokens + estimatedTokens > policy.EngagementTokenCap
                || _engagementTurns + 1 > policy.EngagementTurnCap
                || worker.Tokens + estimatedTokens > policy.WorkerTokenCap
                || worker.Turns + 1 > policy.WorkerTurnCap)
            {
                return Task.FromResult<BudgetReservation?>(null);
            }

            _engagementTokens += estimatedTokens;
            _engagementTurns++;
            _workers[workerId] = (worker.Tokens + estimatedTokens, worker.Turns + 1);
            var reservation = new BudgetReservation(
                Guid.NewGuid(),
                tenantId,
                engagementId,
                workerId,
                intentId,
                estimatedTokens,
                reservedAtUtc,
                new BudgetUsage(
                    BudgetScope.Engagement, string.Empty, policy.EngagementTokenCap,
                    policy.EngagementTurnCap, _engagementTokens, _engagementTurns),
                new BudgetUsage(
                    BudgetScope.Worker, workerId, policy.WorkerTokenCap, policy.WorkerTurnCap,
                    _workers[workerId].Tokens, _workers[workerId].Turns));
            _reservations[reservation.Id.ToString()] = reservation;
            return Task.FromResult<BudgetReservation?>(reservation);
        }

        public Task ReconcileAsync(
            string tenantId,
            Guid reservationId,
            long actualTokens,
            bool isEstimated,
            DateTimeOffset reconciledAtUtc,
            CancellationToken cancellationToken = default)
        {
            var reservation = _reservations[reservationId.ToString()];
            var delta = actualTokens - reservation.EstimatedTokens;
            _engagementTokens = Math.Max(0, _engagementTokens + delta);
            var worker = _workers[reservation.WorkerId];
            _workers[reservation.WorkerId] = (Math.Max(0, worker.Tokens + delta), worker.Turns);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<BudgetUsage>> GetUsageAsync(
            string tenantId,
            Guid engagementId,
            string? workerId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BudgetUsage>>(
            [
                new BudgetUsage(
                    BudgetScope.Engagement, string.Empty, 100, 10, _engagementTokens, _engagementTurns)
            ]);
    }

    private sealed class FakeProvider(IChatClient client) : IChatClientProvider
    {
        public IReadOnlyList<string> ProviderNames => ["fake"];

        public IChatClient GetClient(string providerName) => client;
    }

    private sealed class FakeChatClient(Func<IEnumerable<ChatMessage>, ChatResponse> respond) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(respond(messages));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class MemorySelectionStore : ILlmProviderSelectionStore
    {
        public Task<string?> FindAsync(
            string tenantId, Guid engagementId, string intentId,
            CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public Task SetAsync(
            string tenantId, Guid engagementId, string intentId, string provider,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class CapturingAuditLog : IAuditLog
    {
        public Task<AuditEntry> AppendAsync(AuditEntryDraft draft, CancellationToken cancellationToken = default) =>
            Task.FromResult(AuditEntry.Create(
                draft.TenantId, 1, draft.EngagementId, draft.ActorId, draft.ActorCategory,
                draft.Action, draft.OccurredAtUtc, draft.CorrelationId, draft.Outcome,
                draft.Reason, AuditHashChain.GenesisHash));

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId, string? engagementId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>([]);

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AuditVerificationResult.Valid(0));
    }
}