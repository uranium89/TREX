using System.Net;
using System.Text;
using System.Text.Json;

using Trex.Application.Agent;
using Trex.Application.Llm;
using Trex.Infrastructure.Llm;

namespace Trex.AgentRuntime.Tests.Llm;

public sealed class PiBridgeAutonomousRunnerTests
{
    private static readonly Guid EngagementId = Guid.Parse("99999999-9999-9999-9999-999999999999");

    [Fact]
    public async Task Completed_run_maps_usage_and_sends_bounded_request()
    {
        string? capturedBody = null;
        var handler = new StubHandler(async (request, cancellationToken) =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/abort", StringComparison.Ordinal))
            {
                return Json(HttpStatusCode.OK, "{}");
            }

            capturedBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return Json(
                HttpStatusCode.OK,
                """{"runId":"run-1","status":"Completed","summaryText":"observed headers","toolCallsExecuted":3,"usage":{"inputTokens":100,"outputTokens":50,"totalTokens":150},"trace":["trex.list_tools: ok"]}""");
        });
        var options = new PiBridgeOptions { Enabled = true, BaseUrl = "http://pi.test" };
        using var bridge = new PiBridgeHttpClient(options, handler);
        var runner = new PiBridgeAutonomousRunner(bridge, options);

        var result = await runner.RunEngagementCycleAsync(Request(modelId: "auto"));

        Assert.Equal(RunnerCycleStatus.Completed, result.Status);
        Assert.Equal(3, result.ToolCallsExecuted);
        Assert.Equal(100, result.InputTokens);
        Assert.Equal(50, result.OutputTokens);
        Assert.Equal(150, result.TotalTokens);
        Assert.Equal("observed headers", result.SummaryExcerpt);

        Assert.NotNull(capturedBody);
        using var body = JsonDocument.Parse(capturedBody);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("modelId").ValueKind);
        Assert.Equal("high", body.RootElement.GetProperty("thinkingMode").GetString());
        Assert.Equal(10, body.RootElement.GetProperty("maxTurns").GetInt32());
        Assert.Contains(
            "https://target.test/",
            body.RootElement.GetProperty("prompt").GetString(),
            StringComparison.Ordinal);
        Assert.Contains(
            "TREX_UNTRUSTED_BEGIN",
            body.RootElement.GetProperty("prompt").GetString(),
            StringComparison.Ordinal);
        Assert.Contains(
            "Approval required",
            body.RootElement.GetProperty("systemPrompt").GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Approval_required_maps_to_blocked()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json(
            HttpStatusCode.OK,
            """{"status":"ApprovalRequired","summaryText":"waiting","toolCallsExecuted":1,"usage":{"inputTokens":10,"outputTokens":2,"totalTokens":12},"trace":[]}""")));
        var options = new PiBridgeOptions { Enabled = true, BaseUrl = "http://pi.test" };
        using var bridge = new PiBridgeHttpClient(options, handler);
        var runner = new PiBridgeAutonomousRunner(bridge, options);

        var result = await runner.RunEngagementCycleAsync(Request());

        Assert.Equal(RunnerCycleStatus.Blocked, result.Status);
        Assert.Contains("approval", result.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Cancellation_aborts_the_in_flight_bridge_run()
    {
        var abortCalls = 0;
        var handler = new StubHandler(async (request, cancellationToken) =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/abort", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref abortCalls);
                return Json(HttpStatusCode.OK, "{}");
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return Json(HttpStatusCode.OK, "{}");
        });
        var options = new PiBridgeOptions { Enabled = true, BaseUrl = "http://pi.test" };
        using var bridge = new PiBridgeHttpClient(options, handler);
        var runner = new PiBridgeAutonomousRunner(bridge, options);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var result = await runner.RunEngagementCycleAsync(Request(), cancellation.Token);

        Assert.Equal(RunnerCycleStatus.Blocked, result.Status);
        Assert.Equal(1, abortCalls);
    }

    [Fact]
    public async Task Disabled_bridge_fails_closed_without_http()
    {
        var calls = 0;
        var handler = new StubHandler((_, _) =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(Json(HttpStatusCode.OK, "{}"));
        });
        var options = new PiBridgeOptions { Enabled = false };
        using var bridge = new PiBridgeHttpClient(options, handler);
        var runner = new PiBridgeAutonomousRunner(bridge, options);

        var result = await runner.RunEngagementCycleAsync(Request());

        Assert.Equal(RunnerCycleStatus.Blocked, result.Status);
        Assert.Equal(0, calls);
    }

    private static PiAutonomousRunRequest Request(string modelId = "pi-model") => new(
        "tenant-a",
        EngagementId,
        new ResolvedLlmProfile(
            Guid.NewGuid(), "pi-profile", "Pi", modelId, null, null, "high", 60, 1, IsPiHarness: true),
        "https://target.test/",
        ["Passive", "ActiveRead"],
        ["web.http_inspect"],
        RemainingTokenBudget: 1000,
        MaxTurns: 10,
        CorrelationId: "corr-1");

    private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private sealed class StubHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }
}