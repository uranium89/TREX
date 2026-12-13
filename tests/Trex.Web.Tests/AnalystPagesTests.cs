using System.Net;

using BlazorBlueprint.Components;
using BlazorBlueprint.Primitives;

using Bunit;

using Trex.Application.Chat;
using Trex.Application.Evidence;
using Trex.Application.Findings;
using Trex.Domain.Findings;
using Trex.Web.Components.Pages;
using Trex.Web.Components.Shared;

namespace Trex.Web.Tests;

public sealed class AnalystPagesTests
{
    [Fact]
    public async Task Findings_renders_severity_and_opens_detail_sheet_without_raw_markup()
    {
        await using var context = new BunitContext();
        var findingId = Guid.NewGuid();
        var engagementId = Guid.NewGuid();
        var item = new FindingListItem(
            findingId, engagementId, "Alpha", "<script>alert(1)</script> XSS",
            FindingStatus.Proposed, 9.1m, "Critical", "CWE-79",
            "app.lab.example", 443, DateTimeOffset.UtcNow, 1, 0, null);
        var detail = new FindingDetailView(
            item, "Summary text for the finding.", "Original claim text",
            "CVSS:4.0/AV:N", "Computed", null, "Tool", "src-1",
            "operator-1", DateTimeOffset.UtcNow, [], [], []);

        context.AddTrexWebTestServices(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/api/governance/findings")
            {
                return StubHttpMessageHandler.JsonResponse(new FindingPage([item], 1, 1, 20));
            }

            if (path == $"/api/governance/findings/{findingId}")
            {
                return StubHttpMessageHandler.JsonResponse(detail);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cut = context.Render(builder =>
        {
            builder.OpenComponent<BbPortalHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<Findings>(1);
            builder.CloseComponent();
        });

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Critical", cut.Markup);
            Assert.Contains("XSS", cut.Markup);
        });
        Assert.DoesNotContain("<script>alert(1)</script>", cut.Markup);
        Assert.DoesNotContain("modal-backdrop", cut.Markup);

        var open = cut.FindAll("button").First(b => b.TextContent.Contains("Open", StringComparison.Ordinal));
        await open.ClickAsync();

        cut.WaitForAssertion(() => Assert.True(cut.FindComponent<BbSheet>().Instance.Open));
    }

    [Fact]
    public async Task Traffic_requires_confirmation_before_delete_and_opens_link_dialog()
    {
        await using var context = new BunitContext();
        var flowId = Guid.NewGuid();
        var flow = new RecordedHttpFlow(
            flowId, "tenant-a", Guid.NewGuid(), "BrowserExtension", DateTimeOffset.UtcNow,
            "app.lab.example", "GET", "https://app.lab.example/login", "/login", 200,
            "text/html", 1234, "h", "b", "h", "preview", null, new string('a', 64));
        var handler = context.AddTrexWebTestServices(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/api/traffic/status")
            {
                return StubHttpMessageHandler.JsonResponse(new TrafficStatusView(true, 8080, 1));
            }

            if (path == "/api/traffic" && request.Method == HttpMethod.Get)
            {
                return StubHttpMessageHandler.JsonResponse(new TrafficFlowPage([flow], 1, 1, 50));
            }

            if (path == "/api/traffic" && request.Method == HttpMethod.Delete)
            {
                return StubHttpMessageHandler.JsonResponse(new { deleted = 1 });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cut = context.Render(builder =>
        {
            builder.OpenComponent<BbPortalHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<Traffic>(1);
            builder.CloseComponent();
        });

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Recording", cut.Markup);
            Assert.Contains("/login", cut.Markup);
        });
        Assert.DoesNotContain("modal-backdrop", cut.Markup);
        Assert.DoesNotContain("status-pill", cut.Markup);

        var deleteBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Delete this target", StringComparison.Ordinal));
        await deleteBtn.ClickAsync();

        Assert.DoesNotContain(handler.Requests, r => r.Method == HttpMethod.Delete);
        var dialog = cut.FindComponents<ConfirmActionDialog>().First(d => d.Instance.Open);
        var confirmBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Delete flows", StringComparison.Ordinal));
        await confirmBtn.ClickAsync();

        cut.WaitForAssertion(() =>
            Assert.Contains(handler.Requests, r => r.Method == HttpMethod.Delete));
    }

    [Fact]
    public async Task Chat_renders_side_question_badge_traces_and_todo_sheet()
    {
        await using var context = new BunitContext();
        var conversationId = Guid.NewGuid();
        var engagementId = Guid.NewGuid();
        var summary = new ChatConversationSummary(
            conversationId, engagementId, "mainagent", "Advisory session",
            "operator-1", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 2);
        var detail = new ChatConversationDetail(
            summary,
            [
                new ChatMessageView(
                    Guid.NewGuid(), "Assistant", "Review the finding.",
                    [], [new ChatToolTrace("http.get", "Allowed", "Fetched headers")],
                    DateTimeOffset.UtcNow)
            ]);

        context.AddTrexWebTestServices(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/api/chat/conversations")
            {
                return StubHttpMessageHandler.JsonResponse(new List<ChatConversationSummary> { summary });
            }

            if (path == $"/api/chat/conversations/{conversationId}")
            {
                return StubHttpMessageHandler.JsonResponse(detail);
            }

            if (path == $"/api/governance/engagements/{engagementId}/intents")
            {
                return StubHttpMessageHandler.JsonResponse(new List<object>());
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cut = context.Render(builder =>
        {
            builder.OpenComponent<BbPortalHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<Chat>(1);
            builder.CloseComponent();
        });

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Side question", cut.Markup);
            Assert.Contains("http.get", cut.Markup);
            Assert.Contains("Review the finding.", cut.Markup);
        });
        Assert.DoesNotContain("status-pill", cut.Markup);
        Assert.False(cut.FindComponent<BbSheet>().Instance.Open);

        var todoBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Todo", StringComparison.Ordinal));
        await todoBtn.ClickAsync();

        cut.WaitForAssertion(() => Assert.True(cut.FindComponent<BbSheet>().Instance.Open));
    }
}