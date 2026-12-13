using System.Net;

using BlazorBlueprint.Components;
using BlazorBlueprint.Primitives;

using Bunit;

using Trex.Application.Governance.Contracts;
using Trex.Application.Graph;
using Trex.Application.Llm;
using Trex.Application.Tools;
using Trex.Application.Workspace;
using Trex.Domain.Engagements;
using Trex.Domain.Graph;
using Trex.Web.Components.Pages;

namespace Trex.Web.Tests;

public sealed class OperationsPagesTests
{
    [Fact]
    public async Task Assets_switches_between_hierarchy_and_table_views()
    {
        await using var context = new BunitContext();
        var asset = new GlobalAssetItem(
            Guid.NewGuid(), Guid.NewGuid(), "Alpha", AssetType.Host, "app.lab.example",
            "proxy", null, null, 2, DateTimeOffset.UtcNow);
        context.AddTrexWebTestServices(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            return path == "/api/governance/assets"
                ? StubHttpMessageHandler.JsonResponse(new AssetSearchPage([asset], 1, 1, 50, "type:host"))
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cut = context.Render(builder =>
        {
            builder.OpenComponent<BbPortalHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<Assets>(1);
            builder.CloseComponent();
        });

        cut.WaitForAssertion(() => Assert.Contains("app.lab.example", cut.Markup));

        var tableTab = cut.FindAll("button").First(b => b.TextContent.Contains("Table", StringComparison.Ordinal));
        await tableTab.ClickAsync();

        cut.WaitForAssertion(() => Assert.Contains("Discovered", cut.Markup));
        Assert.DoesNotContain("modal-backdrop", cut.Markup);
    }

    [Fact]
    public async Task Workspace_renders_file_preview_html_encoded()
    {
        await using var context = new BunitContext();
        var engagementId = Guid.NewGuid();
        context.AddTrexWebTestServices(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/api/governance/engagements")
            {
                return StubHttpMessageHandler.JsonResponse(new List<EngagementListItem>
                {
                    new(engagementId, "Alpha", EngagementState.Draft, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, null)
                });
            }

            if (path == $"/api/engagements/{engagementId:D}/workspace/files")
            {
                return StubHttpMessageHandler.JsonResponse(new List<WorkspaceEntry>
                {
                    new("notes.txt", "notes.txt", false, 42, DateTimeOffset.UtcNow)
                });
            }

            if (path == $"/api/engagements/{engagementId:D}/workspace/preview")
            {
                return StubHttpMessageHandler.JsonResponse(new WorkspacePreview(
                    "notes.txt", "<script>alert(2)</script> hello", 42, false, false, true));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cut = context.Render(builder =>
        {
            builder.OpenComponent<BbPortalHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<Workspace>(1);
            builder.CloseComponent();
        });

        cut.WaitForAssertion(() => Assert.Contains("Workspace", cut.Markup));

        var select = cut.FindComponent<BbSelect<string>>();
        await cut.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync(engagementId.ToString()));
        cut.WaitForAssertion(() => Assert.Contains("notes.txt", cut.Markup));

        var fileBtn = cut.FindAll("button").First(b => b.TextContent.Contains("notes.txt", StringComparison.Ordinal));
        await fileBtn.ClickAsync();

        cut.WaitForAssertion(() => Assert.Contains("hello", cut.Markup));
        Assert.DoesNotContain("<script>alert(2)</script>", cut.Markup);
    }

    [Fact]
    public async Task ToolExecution_renders_runs_and_detail_card()
    {
        await using var context = new BunitContext();
        var run = new ToolExecutionItem(
            Guid.NewGuid(), Guid.NewGuid(), "Alpha", null, "nmap", "Allowed",
            "app.lab.example:443", 0, 120, "sha256:abc", "-p 443", "1 open port",
            DateTimeOffset.UtcNow);
        context.AddTrexWebTestServices(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            return path == "/api/tools/executions"
                ? StubHttpMessageHandler.JsonResponse(new ToolExecutionPage([run], 1, 1, 25))
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cut = context.Render(builder =>
        {
            builder.OpenComponent<BbPortalHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<ToolExecution>(1);
            builder.CloseComponent();
        });

        cut.WaitForAssertion(() => Assert.Contains("nmap", cut.Markup));
        Assert.DoesNotContain("status-pill", cut.Markup);

        var view = cut.FindAll("button").First(b => b.TextContent.Contains("View", StringComparison.Ordinal));
        await view.ClickAsync();

        cut.WaitForAssertion(() => Assert.Contains("1 open port", cut.Markup));
    }

    [Fact]
    public async Task LlmRecording_renders_summary_and_calls_table()
    {
        await using var context = new BunitContext();
        var call = new LlmCallRecordItem(
            Guid.NewGuid(), Guid.NewGuid(), "Alpha", "worker-1", null, "Allowed",
            "redacted excerpt", false, "mock", DateTimeOffset.UtcNow);
        context.AddTrexWebTestServices(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/api/governance/llm/recording/summary")
            {
                return StubHttpMessageHandler.JsonResponse(
                    new LlmRecordingSummary(1, 0, 500, 1, DateTimeOffset.UtcNow));
            }

            if (path == "/api/governance/llm/recording")
            {
                return StubHttpMessageHandler.JsonResponse(new LlmRecordingPage([call], 1, 1, 20));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cut = context.Render(builder =>
        {
            builder.OpenComponent<BbPortalHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<LlmRecording>(1);
            builder.CloseComponent();
        });

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("worker-1", cut.Markup);
            Assert.Contains("redacted excerpt", cut.Markup);
        });
        Assert.DoesNotContain("status-pill", cut.Markup);
        Assert.DoesNotContain("modal-backdrop", cut.Markup);
    }
}