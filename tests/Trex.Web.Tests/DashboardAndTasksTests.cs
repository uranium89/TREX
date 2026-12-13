using System.Net;

using BlazorBlueprint.Components;
using BlazorBlueprint.Primitives;

using Bunit;

using Trex.Application.Governance.Contracts;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;
using Trex.Web.Components.Pages;
using Trex.Web.Components.Shared;

namespace Trex.Web.Tests;

public sealed class DashboardAndTasksTests
{
    [Fact]
    public async Task Dashboard_renders_kpis_and_requires_confirmation_to_clear_global_stop()
    {
        await using var context = new BunitContext();
        var stopActive = true;
        var handler = context.AddTrexWebTestServices(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/api/governance/dashboard")
            {
                return StubHttpMessageHandler.JsonResponse(new DashboardSummaryView(
                    new EngagementCountsByState(1, 0, 0, 2, 1, 0, 0),
                    PendingApprovalsCount: 3,
                    new FindingSeveritySummary(1, 2, 0, 0, 0, 1, 2),
                    TotalTokensUsed: 12000,
                    TotalActiveWorkers: 2,
                    GlobalStopActive: stopActive,
                    GlobalStopReason: "Emergency halt",
                    ActiveEngagements:
                    [
                        new ActiveEngagementCard(Guid.NewGuid(), "Alpha Audit", EngagementState.Running, DateTimeOffset.UtcNow)
                    ],
                    RecentAudit: []));
            }

            if (path == "/api/governance/clear-global-stop" && request.Method == HttpMethod.Post)
            {
                stopActive = false;
                return StubHttpMessageHandler.JsonResponse(new StopSummary(
                    StopScope.Global, false, null, null, null, "web-operator", DateTimeOffset.UtcNow));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cut = context.Render(builder =>
        {
            builder.OpenComponent<BbPortalHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<Dashboard>(1);
            builder.CloseComponent();
        });

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Global stop is active", cut.Markup);
            Assert.Contains("Emergency halt", cut.Markup);
            Assert.Contains("Alpha Audit", cut.Markup);
        });

        Assert.DoesNotContain(".modal-backdrop", cut.Markup);
        Assert.DoesNotContain("status-pill", cut.Markup);

        var clearBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Clear global stop", StringComparison.Ordinal));
        await clearBtn.ClickAsync();

        Assert.DoesNotContain(handler.Requests, r => r.RequestUri?.AbsolutePath == "/api/governance/clear-global-stop");

        var dialog = cut.FindComponent<ConfirmActionDialog>();
        Assert.True(dialog.Instance.Open);

        var confirmBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Confirm clear global stop", StringComparison.Ordinal));
        await confirmBtn.ClickAsync();

        Assert.Contains(handler.Requests, r => r.RequestUri?.AbsolutePath == "/api/governance/clear-global-stop");
    }

    [Fact]
    public async Task Engagements_switches_tabs_and_creates_draft_via_sheet_drawer()
    {
        await using var context = new BunitContext();
        var createdId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var handler = context.AddTrexWebTestServices(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/api/governance/categories")
            {
                return StubHttpMessageHandler.JsonResponse(Array.Empty<EngagementCategoryView>());
            }

            if (path == "/api/governance/templates")
            {
                return StubHttpMessageHandler.JsonResponse(Array.Empty<TemplateListItem>());
            }

            if (path == "/api/governance/engagements" && request.Method == HttpMethod.Get)
            {
                return StubHttpMessageHandler.JsonResponse(new EngagementWorkspacePage(
                    [
                        new EngagementWorkspaceRow(
                            rowId, "Perimeter Scan", EngagementState.Draft,
                            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
                            "External", "Verify exposure", null, null, null,
                            false, 0, 2, 1, 0, 0, 0, false)
                    ],
                    1, 20, 1));
            }

            if (path == "/api/governance/archives")
            {
                return StubHttpMessageHandler.JsonResponse(new[]
                {
                    new EngagementArchiveSummary(
                        Guid.NewGuid(), rowId, "Verified", DateTimeOffset.UtcNow, null, null, null)
                });
            }

            if (path == "/api/governance/engagements/workspace" && request.Method == HttpMethod.Post)
            {
                return StubHttpMessageHandler.JsonResponse(new EngagementWorkspaceRow(
                    createdId, "New API Assessment", EngagementState.Draft,
                    DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
                    null, null, null, null, null, false, 0, 0, 0, 0, 0, 0, false));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cut = context.Render(builder =>
        {
            builder.OpenComponent<BbPortalHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<Engagements>(1);
            builder.CloseComponent();
        });

        cut.WaitForAssertion(() => Assert.Contains("Perimeter Scan", cut.Markup));
        Assert.DoesNotContain("modal-backdrop", cut.Markup);
        Assert.DoesNotContain("status-pill", cut.Markup);

        var archivedTab = cut.FindAll("button[role='tab']").First(b => b.TextContent.Contains("Archived", StringComparison.Ordinal));
        await archivedTab.ClickAsync();

        cut.WaitForAssertion(() => Assert.Contains("Restore as Draft", cut.Markup));

        var newTaskButton = cut.FindAll("button").First(b => b.TextContent.Contains("New task", StringComparison.Ordinal));
        await newTaskButton.ClickAsync();

        var sheet = cut.FindComponent<BbSheet>();
        Assert.True(sheet.Instance.Open);

        var nameInput = cut.FindComponents<BbInput>().First(i => i.Instance.Id == "drawer-name");
        await nameInput.InvokeAsync(() => nameInput.Instance.JsOnChange("New API Assessment"));

        var createButton = cut.FindAll("button").First(b => b.TextContent.Contains("Create draft", StringComparison.Ordinal));
        await createButton.ClickAsync();

        Assert.Contains(handler.Requests, r => r.RequestUri?.AbsolutePath == "/api/governance/engagements/workspace");
    }

    [Fact]
    public async Task Templates_renders_empty_error_and_populated_table_states()
    {
        await using var emptyContext = new BunitContext();
        emptyContext.AddTrexWebTestServices(request =>
            request.RequestUri?.AbsolutePath == "/api/governance/templates"
                ? StubHttpMessageHandler.JsonResponse(Array.Empty<TemplateListItem>())
                : new HttpResponseMessage(HttpStatusCode.NotFound));

        var emptyCut = emptyContext.Render<Templates>();
        emptyCut.WaitForAssertion(() => Assert.Contains("No templates are configured for this tenant.", emptyCut.Markup));

        await using var errorContext = new BunitContext();
        errorContext.AddTrexWebTestServices(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        var errorCut = errorContext.Render<Templates>();
        errorCut.WaitForAssertion(() => Assert.Contains("Could not load templates", errorCut.Markup));

        await using var populatedContext = new BunitContext();
        populatedContext.AddTrexWebTestServices(request =>
            request.RequestUri?.AbsolutePath == "/api/governance/templates"
                ? StubHttpMessageHandler.JsonResponse(new[]
                {
                    new TemplateListItem(
                        Guid.NewGuid(),
                        "Web Baseline",
                        2,
                        1,
                        new Dictionary<ActionClass, ApprovalMode>(),
                        100,
                        50000,
                        900,
                        [new RateLimitSummary("http", 30, TimeSpan.FromMinutes(1))],
                        ["httpx", "nuclei"])
                })
                : new HttpResponseMessage(HttpStatusCode.NotFound));

        var populatedCut = populatedContext.Render<Templates>();
        populatedCut.WaitForAssertion(() =>
        {
            Assert.NotNull(populatedCut.FindComponent<BbDataTable<TemplateListItem>>());
            Assert.Contains("Web Baseline", populatedCut.Markup);
            Assert.Contains("httpx", populatedCut.Markup);
        });
    }
}