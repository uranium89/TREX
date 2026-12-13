using System.Net;

using BlazorBlueprint.Components;

using Bunit;

using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Governance.Contracts;
using Trex.Application.Identity;
using Trex.Web.Components.Layout;

namespace Trex.Web.Tests;

public sealed class OperatorShellTests
{
    [Fact]
    public async Task OperatorSidebar_renders_all_routes_and_pending_approval_badge()
    {
        await using var context = new BunitContext();
        context.AddTrexWebTestServices(request =>
            request.RequestUri?.AbsolutePath == "/api/governance/approvals/pending-count"
                ? StubHttpMessageHandler.JsonResponse(new PendingApprovalCount(3))
                : new HttpResponseMessage(HttpStatusCode.NotFound));

        var cut = context.Render<BbSidebarProvider>(p => p
            .AddChildContent<OperatorSidebar>());

        var expectedRoutes = new[]
        {
            "/dashboard", "/chat", "/engagements", "/findings", "/traffic",
            "/tool-execution", "/llm-recording", "/assets", "/asset-sync",
            "/workspace", "/browser", "/system/llm", "/system/agents",
            "/system/mcp", "/system/skills", "/system/tools",
            "/system/notifications", "/system/interception-rules",
            "/system/asset-interception", "/system/approvals",
            "/system/accounts", "/system/agent-keys", "/system/logs",
            "/system/settings"
        };

        var hrefs = cut.FindAll("a")
            .Select(a => a.GetAttribute("href"))
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var route in expectedRoutes)
        {
            Assert.Contains(route, hrefs);
        }

        var badge = cut.FindComponent<BbSidebarMenuBadge>();
        Assert.Equal("3", badge.Markup is not null ? cut.Find("[aria-label='3 pending approvals']").TextContent.Trim() : string.Empty);
    }

    [Fact]
    public async Task TopBar_hides_dev_identity_by_default_and_shows_sign_in_when_unauthenticated()
    {
        await using var context = new BunitContext();
        context.AddTrexWebTestServices();

        var cut = context.Render<BbSidebarProvider>(p => p
            .AddChildContent<TopBar>());

        Assert.Empty(cut.FindAll(".dev-identity-badge"));
        Assert.Contains("Sign in", cut.Markup);
        Assert.NotNull(cut.FindComponent<BbSidebarTrigger>());
    }

    [Fact]
    public async Task TopBar_shows_dev_identity_when_configured_and_user_menu_when_authenticated()
    {
        await using var context = new BunitContext();
        context.AddTrexWebTestServices(
            responder: request => request.RequestUri?.AbsolutePath == "/auth/me"
                ? StubHttpMessageHandler.JsonResponse(new CurrentSessionView(
                    "alice@trex.local",
                    "tenant-a",
                    ["Operator"],
                    []))
                : new HttpResponseMessage(HttpStatusCode.NotFound),
            configValues: new Dictionary<string, string?>
            {
                ["Trex:ShowDevelopmentIdentity"] = "true",
                ["Trex:WebActorId"] = "dev-alice",
                ["Trex:TenantId"] = "tenant-a"
            });

        var cut = context.Render<BbSidebarProvider>(p => p
            .AddChildContent<TopBar>());

        Assert.Contains("Development identity:", cut.Markup);
        Assert.Contains("dev-alice", cut.Markup);
        Assert.Contains("alice@trex.local", cut.Markup);
        Assert.NotNull(cut.FindComponent<BbDropdownMenu>());
    }

    [Fact]
    public async Task GlobalSearchModal_opens_searches_and_navigates_on_selection()
    {
        await using var context = new BunitContext();
        var handler = context.AddTrexWebTestServices(request =>
        {
            if (request.RequestUri?.AbsolutePath == "/api/governance/search")
            {
                return StubHttpMessageHandler.JsonResponse(new GlobalSearchResponse(
                [
                    new GlobalSearchResultItem("Page", "findings", "Findings", "Triage findings", "/findings")
                ]));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var root = context.Render<MainLayout>();
        var modal = root.FindComponent<GlobalSearchModal>();

        await modal.InvokeAsync(() => modal.Instance.OpenAsync());
        await modal.InvokeAsync(() => modal.Instance.OnSearchQueryChangedAsync("find"));

        Assert.Contains(handler.Requests, r => r.RequestUri?.PathAndQuery == "/api/governance/search?q=find");
        root.WaitForAssertion(() =>
        {
            Assert.Contains("Triage findings", root.Markup);
            Assert.NotNull(root.FindComponent<BbCommandItem>());
        });

        var item = root.FindComponent<BbCommandItem>();
        await item.InvokeAsync(() => item.Instance.OnSelect.InvokeAsync());

        var nav = context.Services.GetRequiredService<NavigationManager>();
        Assert.EndsWith("/findings", nav.Uri, StringComparison.Ordinal);
    }
}