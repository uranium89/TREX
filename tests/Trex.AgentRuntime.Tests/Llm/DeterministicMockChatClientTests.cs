using Microsoft.Extensions.AI;

using Trex.Application.Llm.Testing;

namespace Trex.AgentRuntime.Tests.Llm;

public sealed class DeterministicMockChatClientTests
{
    [Fact]
    public async Task Responses_are_returned_in_scripted_order()
    {
        var client = new DeterministicMockChatClient(
        [
            MockResponse.TextResponse("first", new MockUsage(10, 2)),
            MockResponse.TextResponse("second", new MockUsage(20, 3))
        ]);

        var first = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "one")]);
        var second = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "two")]);

        Assert.Equal("first", first.Text);
        Assert.Equal(12, first.Usage!.TotalTokenCount);
        Assert.Equal("second", second.Text);
        Assert.Equal(2, client.Requests.Count);
        Assert.Equal(0, client.RemainingResponses);
    }

    [Fact]
    public async Task Unexpected_request_fails_clearly()
    {
        var client = new DeterministicMockChatClient([]);

        var exception = await Assert.ThrowsAsync<UnexpectedMockRequestException>(
            () => client.GetResponseAsync([new ChatMessage(ChatRole.User, "unexpected")]));

        Assert.Contains("unexpected request", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unexpected", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Explicit_failure_is_thrown()
    {
        var client = new DeterministicMockChatClient(
            [MockResponse.Failed(new InvalidOperationException("provider down"))]);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GetResponseAsync([new ChatMessage(ChatRole.User, "go")]));

        Assert.Equal("provider down", exception.Message);
    }

    [Fact]
    public async Task Delay_honors_cancellation()
    {
        var client = new DeterministicMockChatClient(
            [MockResponse.TextResponse("late", delay: TimeSpan.FromSeconds(10))]);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetResponseAsync([new ChatMessage(ChatRole.User, "go")], cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task Reset_replays_the_deterministic_script()
    {
        var client = new DeterministicMockChatClient([MockResponse.TextResponse("same")]);

        var first = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "one")]);
        client.Reset();
        var second = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "two")]);

        Assert.Equal(first.Text, second.Text);
        Assert.Single(client.Requests);
    }

    [Fact]
    public async Task Tool_calls_are_exposed_as_function_call_content()
    {
        var client = new DeterministicMockChatClient(
        [
            MockResponse.ToolCallResponse(
                new MockToolCall("call-1", "http.get", "{\"url\":\"https://lab.example\"}"))
        ]);

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "read")]);

        var call = Assert.Single(response.Messages.SelectMany(message => message.Contents).OfType<FunctionCallContent>());
        Assert.Equal("http.get", call.Name);
        Assert.Equal("https://lab.example", call.Arguments!["url"]!.ToString());
    }

    [Fact]
    public async Task Streaming_yields_chunks_tool_calls_and_usage()
    {
        var client = new DeterministicMockChatClient(
        [
            MockResponse.ToolCallResponse(
                new MockToolCall("call-1", "http.get", "{\"url\":\"https://lab.example\"}"),
                text: "reading",
                usage: new MockUsage(5, 3))
        ],
        streamChunkSize: 3);

        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "read")]))
        {
            updates.Add(update);
        }

        Assert.Equal(3, updates.Count(update => !string.IsNullOrEmpty(update.Text)));
        Assert.Contains(updates, update => update.Contents.OfType<FunctionCallContent>().Any());
        Assert.Contains(updates, update => update.Contents.OfType<UsageContent>().Any());
        Assert.Equal("reading", string.Concat(updates.Select(update => update.Text)));
    }

    [Fact]
    public async Task Replay_is_deterministic_across_instances()
    {
        static DeterministicMockChatClient Create() => new(
        [
            MockResponse.TextResponse("a"),
            MockResponse.TextResponse("b")
        ]);

        var first = Create();
        var second = Create();
        var firstText = new List<string>();
        var secondText = new List<string>();
        foreach (var client in new[] { first, second })
        {
            var target = ReferenceEquals(client, first) ? firstText : secondText;
            target.Add((await client.GetResponseAsync([new ChatMessage(ChatRole.User, "x")])).Text);
            target.Add((await client.GetResponseAsync([new ChatMessage(ChatRole.User, "y")])).Text);
        }

        Assert.Equal(firstText, secondText);
    }
}