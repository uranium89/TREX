using System.Net;

using BlazorBlueprint.Components;
using BlazorBlueprint.Primitives;

using Bunit;

using Trex.Application.Findings;
using Trex.Application.Governance.Contracts;
using Trex.Application.Graph;
using Trex.Domain.Graph;
using Trex.Web.Components.Engagements.Tabs;
using Trex.Web.Components.Shared;

namespace Trex.Web.Tests;

public sealed class EngagementTabsTests
{
    [Fact]
    public async Task RetestsTab_opens_dialog_and_submits_retest_request()
    {
        await using var context = new BunitContext();
        var engagementId = Guid.NewGuid();
        var findingId = Guid.NewGuid();

        var handler = context.AddTrexWebTestServices(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == $"/api/governance/engagements/{engagementId}/retests")
            {
                return StubHttpMessageHandler.JsonResponse(Array.Empty<EngagementRetestItem>());
            }

            if (path == $"/api/governance/findings/{findingId}/retests" && request.Method == HttpMethod.Post)
            {
                return StubHttpMessageHandler.JsonResponse(new FindingRetestView(
                    Guid.NewGuid(), "Fixed", DateTimeOffset.UtcNow, "roe-v1", "manual", 1, "alice", null, null));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cut = context.Render(builder =>
        {
            builder.OpenComponent<BbPortalHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<RetestsTab>(1);
            builder.AddAttribute(2, nameof(RetestsTab.EngagementId), engagementId);
            builder.CloseComponent();
        });

        cut.WaitForAssertion(() => Assert.Contains("No retests recorded.", cut.Markup));

        var openBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Run retest", StringComparison.Ordinal));
        await openBtn.ClickAsync();

        Assert.True(cut.FindComponent<BbDialog>().Instance.Open);

        var findingInput = cut.FindComponents<BbInput>().First(i => i.Instance.Id == "retest-finding");
        await findingInput.InvokeAsync(() => findingInput.Instance.JsOnChange(findingId.ToString("D")));

        var submitBtn = cut.FindComponent<BbDialogFooter>().FindAll("button").First(b => b.TextContent.Contains("Run retest", StringComparison.Ordinal));
        await submitBtn.ClickAsync();

        Assert.Contains(handler.Requests, r => r.RequestUri?.AbsolutePath == $"/api/governance/findings/{findingId}/retests");
    }

    [Fact]
    public async Task TestAssetsTab_renders_StatusBadge_for_authorized_and_denied_assets()
    {
        await using var context = new BunitContext();
        var engagementId = Guid.NewGuid();

        context.AddTrexWebTestServices(request =>
            request.RequestUri?.AbsolutePath == $"/api/governance/engagements/{engagementId}/test-assets"
                ? StubHttpMessageHandler.JsonResponse(new[]
                {
                    new TestAssetView(Guid.NewGuid(), "app.lab.local", "Host", "Authorized", "Explored", DateTimeOffset.UtcNow),
                    new TestAssetView(Guid.NewGuid(), "admin.lab.local", "Host", "Denied", "Denied", DateTimeOffset.UtcNow)
                })
                : new HttpResponseMessage(HttpStatusCode.NotFound));

        var cut = context.Render<TestAssetsTab>(p => p.Add(x => x.EngagementId, engagementId));

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("app.lab.local", cut.Markup);
            Assert.Contains("admin.lab.local", cut.Markup);
            var badges = cut.FindComponents<StatusBadge>();
            Assert.Contains(badges, b => Equals(b.Instance.Status, "Authorized"));
            Assert.Contains(badges, b => Equals(b.Instance.Status, "Denied"));
            Assert.DoesNotContain("status-pill", cut.Markup);
        });
    }

    [Fact]
    public async Task ExplorationGraphTab_toggles_between_svg_canvas_and_accessible_table()
    {
        await using var context = new BunitContext();
        var engagementId = Guid.NewGuid();
        var nodeId = Guid.NewGuid();

        context.AddTrexWebTestServices(request =>
            request.RequestUri?.AbsolutePath == $"/api/governance/engagements/{engagementId}/graph"
                ? StubHttpMessageHandler.JsonResponse(new GraphView(
                    [],
                    [],
                    [
                        new GraphNodeView(
                            nodeId, ExplorationNodeType.Goal, "goal:1", "Verify auth",
                            ExplorationCoverage.Explored, "RoE v1", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)
                    ],
                    [],
                    []))
                : new HttpResponseMessage(HttpStatusCode.NotFound));

        var cut = context.Render<ExplorationGraphTab>(p => p.Add(x => x.EngagementId, engagementId));

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-graph-canvas]")));

        var tableBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Accessible table view", StringComparison.Ordinal));
        await tableBtn.ClickAsync();

        cut.WaitForAssertion(() =>
        {
            Assert.Empty(cut.FindAll("[data-graph-canvas]"));
            Assert.NotNull(cut.FindComponent<BbDataTable<GraphNodeView>>());
            Assert.Contains("Verify auth", cut.Markup);
        });
    }
}