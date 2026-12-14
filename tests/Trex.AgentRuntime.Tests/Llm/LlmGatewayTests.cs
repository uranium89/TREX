using System.Collections.Concurrent;
using System.Text.Json;

using Microsoft.Extensions.AI;

using Trex.Application.Llm;

namespace Trex.AgentRuntime.Tests.Llm;

public sealed class LlmGatewayTests
{
    private static readonly Guid EngagementId = Guid.Parse("88888888-8888-8888-8888-888888888888");

    [Fact]
    public async Task Deterministic_rotation_selects_a_stable_initial_provider()
    {
        var provider = new FakeProvider(
            ("a", new FakeChatClient((_, _) => TextResponse("a"))),
            ("b", new FakeChatClient((_, _) => TextResponse("b"))));
        var store = new MemorySelectionStore();
        var gateway = CreateGateway(provider, store);

        var first = await gateway.GetResponseAsync(Request("intent-1"));
        var second = await gateway.GetResponseAsync(Request("intent-1"));

        Assert.Equal(first.Provider, second.Provider);
        Assert.Equal(first.Provider, await store.FindAsync("tenant-a", EngagementId, "intent-1"));
    }

    [Fact]
    public async Task Failover_is_observable_and_sticky_for_the_intent()
    {
        var provider = new FakeProvider(
            ("a", new FakeChatClient((_, _) => throw new InvalidOperationException("provider down"))),
            ("b", new FakeChatClient((_, _) => TextResponse("b"))));
        var store = new MemorySelectionStore();
        var gateway = CreateGateway(provider, store, rotation: LlmRotationMode.Ordered);

        var response = await gateway.GetResponseAsync(Request("intent-1"));

        Assert.Equal("b", response.Provider);
        Assert.Single(response.Failures);
        Assert.Equal("a", response.Failures[0].Provider);
        Assert.Equal("b", await store.FindAsync("tenant-a", EngagementId, "intent-1"));

        var second = await gateway.GetResponseAsync(Request("intent-1"));
        Assert.Equal("b", second.Provider);
        Assert.Empty(second.Failures);
    }

    [Fact]
    public async Task Restart_uses_the_persisted_selection()
    {
        var provider = new FakeProvider(
            ("a", new FakeChatClient((_, _) => throw new InvalidOperationException("down"))),
            ("b", new FakeChatClient((_, _) => TextResponse("b"))));
        var store = new MemorySelectionStore();
        var first = CreateGateway(provider, store, rotation: LlmRotationMode.Ordered);
        await first.GetResponseAsync(Request("intent-1"));

        var restarted = CreateGateway(provider, store, rotation: LlmRotationMode.Ordered);
        var response = await restarted.GetResponseAsync(Request("intent-1"));

        Assert.Equal("b", response.Provider);
        Assert.Empty(response.Failures);
    }

    [Fact]
    public async Task Concurrent_intents_do_not_share_selection_state()
    {
        var provider = new FakeProvider(
            ("a", new FakeChatClient((_, _) => TextResponse("a"))),
            ("b", new FakeChatClient((_, _) => TextResponse("b"))),
            ("c", new FakeChatClient((_, _) => TextResponse("c"))));
        var store = new MemorySelectionStore();
        var gateway = CreateGateway(provider, store);

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 30)
                .Select(index => gateway.GetResponseAsync(Request($"intent-{index}"))));

        for (var index = 0; index < responses.Length; index++)
        {
            Assert.Equal(
                responses[index].Provider,
                await store.FindAsync("tenant-a", EngagementId, $"intent-{index}"));
        }
    }

    [Fact]
    public async Task All_providers_failing_raises_a_chain_exception()
    {
        var provider = new FakeProvider(
            ("a", new FakeChatClient((_, _) => throw new InvalidOperationException("a down"))),
            ("b", new FakeChatClient((_, _) => throw new InvalidOperationException("b down"))));
        var gateway = CreateGateway(provider, new MemorySelectionStore(), LlmRotationMode.Ordered);

        var exception = await Assert.ThrowsAsync<LlmProviderChainException>(
            () => gateway.GetResponseAsync(Request("intent-1")));

        Assert.Equal(2, exception.Failures.Count);
    }

    [Fact]
    public async Task Structured_schema_and_tools_are_forwarded_to_the_provider()
    {
        ChatOptions? captured = null;
        var schema = JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new { summary = new { type = "string" } }
        });
        var provider = new FakeProvider(
            ("a", new FakeChatClient((_, options) =>
            {
                captured = options;
                return TextResponse("{}");
            })));
        var gateway = CreateGateway(provider, new MemorySelectionStore());
        var request = Request("intent-1") with
        {
            ResponseSchema = schema,
            SchemaName = "agent_proposal",
            Tools =
            [
                new LlmToolDefinition(
                    "http.get",
                    "Read a URL.",
                    JsonSerializer.SerializeToElement(new { type = "object" }))
            ]
        };

        await gateway.GetResponseAsync(request);

        Assert.NotNull(captured);
        Assert.IsType<ChatResponseFormatJson>(captured.ResponseFormat);
        Assert.NotNull(captured.Tools);
        Assert.NotEmpty(captured.Tools);
    }

    [Fact]
    public async Task Streaming_updates_are_forwarded()
    {
        var provider = new FakeProvider(
            ("a", new FakeChatClient(
                (_, _) => TextResponse("hello"),
                _ => [new ChatResponseUpdate(ChatRole.Assistant, "he"), new ChatResponseUpdate(ChatRole.Assistant, "llo")])));
        var gateway = CreateGateway(provider, new MemorySelectionStore());

        var updates = new List<LlmStreamUpdate>();
        await foreach (var update in gateway.StreamAsync(Request("intent-1")))
        {
            updates.Add(update);
        }

        Assert.Equal(2, updates.Count);
        Assert.Equal("hello", string.Concat(updates.Select(update => update.Text)));
    }

    [Fact]
    public async Task Cancellation_is_not_retried_as_failover()
    {
        var provider = new FakeProvider(
            ("a", new FakeChatClient((_, _) => throw new OperationCanceledException())),
            ("b", new FakeChatClient((_, _) => TextResponse("b"))));
        var gateway = CreateGateway(provider, new MemorySelectionStore(), LlmRotationMode.Ordered);

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => gateway.GetResponseAsync(Request("intent-1")));
    }

    [Fact]
    public async Task Database_profiles_take_precedence_over_static_configuration()
    {
        var staticProvider = new FakeProvider(
            ("static", new FakeChatClient((_, _) => throw new InvalidOperationException("static must not run"))));
        var databaseClient = new FakeChatClient((_, _) => TextResponse("from-pi"));
        var resolver = new FakeProfileResolver(
        [
            new ResolvedLlmProfile(
                Guid.NewGuid(), "pi-profile", "Pi", "auto", null, null, "auto", 60, 1, IsPiHarness: true)
        ]);
        var factory = new FakeProfileClientFactory(_ => databaseClient);
        var gateway = new LlmGateway(
            staticProvider,
            new MemorySelectionStore(),
            new LlmGatewayOptions
            {
                Profiles = new Dictionary<string, LlmProfile>
                {
                    ["default"] = new("default", staticProvider.ProviderNames)
                },
                DefaultProfile = "default"
            },
            resolver,
            factory);

        var response = await gateway.GetResponseAsync(Request("intent-1"));

        Assert.Equal("pi-profile", response.Provider);
        Assert.Equal("from-pi", response.Text);
    }

    [Fact]
    public async Task Empty_database_resolution_falls_back_to_static_profiles()
    {
        var provider = new FakeProvider(("static", new FakeChatClient((_, _) => TextResponse("static"))));
        var gateway = new LlmGateway(
            provider,
            new MemorySelectionStore(),
            new LlmGatewayOptions
            {
                Profiles = new Dictionary<string, LlmProfile>
                {
                    ["default"] = new("default", provider.ProviderNames)
                },
                DefaultProfile = "default"
            },
            new FakeProfileResolver([]),
            new FakeProfileClientFactory(_ => throw new InvalidOperationException("not used")));

        var response = await gateway.GetResponseAsync(Request("intent-1"));

        Assert.Equal("static", response.Provider);
        Assert.Equal("static", response.Text);
    }

    private static LlmGateway CreateGateway(
        IChatClientProvider provider,
        ILlmProviderSelectionStore store,
        LlmRotationMode rotation = LlmRotationMode.DeterministicPerIntent) =>
        new(provider, store, new LlmGatewayOptions
        {
            Profiles = new Dictionary<string, LlmProfile>
            {
                ["default"] = new("default", provider.ProviderNames, rotation)
            },
            DefaultProfile = "default"
        });

    private static LlmRequest Request(string intentId) => new()
    {
        TenantId = "tenant-a",
        EngagementId = EngagementId,
        IntentId = intentId,
        Messages = [new LlmMessage(ChatRole.User, "plan")],
        EstimatedOutputTokens = 100
    };

    private static ChatResponse TextResponse(string text) =>
        new(new ChatMessage(ChatRole.Assistant, text))
        {
            Usage = new UsageDetails
            {
                InputTokenCount = 10,
                OutputTokenCount = 5,
                TotalTokenCount = 15
            }
        };

    private sealed class FakeProvider(params (string Name, IChatClient Client)[] clients)
        : IChatClientProvider
    {
        private readonly Dictionary<string, IChatClient> _clients =
            clients.ToDictionary(item => item.Name, item => item.Client, StringComparer.Ordinal);

        public IReadOnlyList<string> ProviderNames => _clients.Keys.ToArray();

        public IChatClient GetClient(string providerName) => _clients[providerName];
    }

    private sealed class FakeChatClient(
        Func<IEnumerable<ChatMessage>, ChatOptions?, ChatResponse> respond,
        Func<IEnumerable<ChatMessage>, IReadOnlyList<ChatResponseUpdate>>? stream = null)
        : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(respond(messages, options));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            foreach (var update in stream?.Invoke(messages) ?? [])
            {
                yield return update;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class MemorySelectionStore : ILlmProviderSelectionStore
    {
        private readonly ConcurrentDictionary<(string, Guid, string), string> _items = new();

        public Task<string?> FindAsync(
            string tenantId,
            Guid engagementId,
            string intentId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.GetValueOrDefault((tenantId, engagementId, intentId)));

        public Task SetAsync(
            string tenantId,
            Guid engagementId,
            string intentId,
            string provider,
            CancellationToken cancellationToken = default)
        {
            _items[(tenantId, engagementId, intentId)] = provider;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeProfileResolver(IReadOnlyList<ResolvedLlmProfile> profiles)
        : ILlmProfileResolver
    {
        public Task<IReadOnlyList<ResolvedLlmProfile>> ResolveForEngagementAsync(
            string tenantId,
            Guid? engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(profiles);
    }

    private sealed class FakeProfileClientFactory(Func<ResolvedLlmProfile, IChatClient> create)
        : ILlmProfileClientFactory
    {
        public IChatClient Create(ResolvedLlmProfile profile) => create(profile);
    }
}