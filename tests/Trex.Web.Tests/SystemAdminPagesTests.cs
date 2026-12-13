using System.Net;

using BlazorBlueprint.Components;
using BlazorBlueprint.Primitives;

using Bunit;

using Trex.Application.Governance;
using Trex.Application.Governance.Contracts;
using Trex.Application.Identity;
using Trex.Application.SystemSettings;
using Trex.Domain.Governance;
using Trex.Domain.Identity;
using Trex.Web.Components.Pages;
using Trex.Web.Components.Pages.Ops;
using Trex.Web.Components.Shared;

namespace Trex.Web.Tests;

public sealed class SystemAdminPagesTests
{
    [Fact]
    public async Task SystemApprovals_blocks_self_approval_for_requester()
    {
        await using var context = new BunitContext();
        var mine = Approval("web-operator");
        var theirs = Approval("other-operator");
        context.AddTrexWebTestServices(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/api/governance/approvals/pending-count")
            {
                return StubHttpMessageHandler.JsonResponse(new { pendingCount = 2 });
            }

            if (path == "/api/governance/approvals")
            {
                return StubHttpMessageHandler.JsonResponse(
                    new ApprovalRecordPage([mine, theirs], 2, 1, 20));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cut = context.Render(builder =>
        {
            builder.OpenComponent<BbPortalHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<SystemApprovals>(1);
            builder.CloseComponent();
        });

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Self-approval blocked", cut.Markup);
            Assert.Contains("other-operator", cut.Markup);
        });

        var allowButtons = cut.FindAll("button")
            .Where(b => b.TextContent.Contains("Allow", StringComparison.Ordinal))
            .ToList();
        Assert.Single(allowButtons);
        Assert.DoesNotContain("modal-backdrop", cut.Markup);
        Assert.DoesNotContain("status-pill", cut.Markup);
    }

    [Fact]
    public async Task SystemAccounts_requires_confirmation_before_disable()
    {
        await using var context = new BunitContext();
        var account = new AccountListItem(
            Guid.NewGuid(), "operator@example.com", "Operator One",
            ["Operator"], "Active", 0, null, DateTimeOffset.UtcNow);
        var disabled = account with { Status = "Disabled" };
        var handler = context.AddTrexWebTestServices(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/api/identity/accounts" && request.Method == HttpMethod.Get)
            {
                return StubHttpMessageHandler.JsonResponse(new List<AccountListItem> { account });
            }

            if (path == $"/api/identity/accounts/{account.Id}/disable")
            {
                return StubHttpMessageHandler.JsonResponse(disabled);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cut = context.Render(builder =>
        {
            builder.OpenComponent<BbPortalHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<SystemAccounts>(1);
            builder.CloseComponent();
        });

        cut.WaitForAssertion(() => Assert.Contains("operator@example.com", cut.Markup));
        Assert.DoesNotContain("modal-backdrop", cut.Markup);
        Assert.DoesNotContain("status-pill", cut.Markup);

        var disableBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Disable");
        await disableBtn.ClickAsync();

        Assert.DoesNotContain(handler.Requests,
            r => r.RequestUri?.AbsolutePath.Contains("/disable", StringComparison.Ordinal) == true);
        var dialog = cut.FindComponent<ConfirmActionDialog>();
        Assert.True(dialog.Instance.Open);

        var confirmBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Disable");
        await confirmBtn.ClickAsync();

        cut.WaitForAssertion(() =>
            Assert.Contains(handler.Requests,
                r => r.RequestUri?.AbsolutePath.Contains("/disable", StringComparison.Ordinal) == true));
    }

    [Fact]
    public async Task SystemSettings_runs_ssrf_check_and_saves()
    {
        await using var context = new BunitContext();
        var settings = new SystemSettingsView(4, "Balanced", 200_000, 100, 20_000, 10, 365);
        context.AddTrexWebTestServices(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/api/system/settings" && request.Method == HttpMethod.Get)
            {
                return StubHttpMessageHandler.JsonResponse(settings);
            }

            if (path == "/api/system/settings" && request.Method == HttpMethod.Put)
            {
                return StubHttpMessageHandler.JsonResponse(settings);
            }

            if (path == "/api/system/settings/ssrf-check")
            {
                return StubHttpMessageHandler.JsonResponse(new SsrfCheckResult(false, "Blocked by egress policy"));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cut = context.Render(builder =>
        {
            builder.OpenComponent<BbPortalHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<BbToastProvider>(2);
            builder.CloseComponent();
            builder.OpenComponent<SystemSettings>(1);
            builder.CloseComponent();
        });

        cut.WaitForAssertion(() => Assert.Contains("Save settings", cut.Markup));

        var checkBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Run self-check", StringComparison.Ordinal));
        await checkBtn.ClickAsync();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Blocked", cut.Markup);
            Assert.Contains("Blocked by egress policy", cut.Markup);
        });

        var saveBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Save settings", StringComparison.Ordinal));
        await saveBtn.ClickAsync();

        cut.WaitForAssertion(() => Assert.Contains("Settings saved.", cut.Markup));
        Assert.DoesNotContain("modal-backdrop", cut.Markup);
    }

    private static ApprovalSummary Approval(string requestedBy) => new(
        Guid.NewGuid(),
        Guid.NewGuid(),
        "http.get",
        ActionClass.ActiveRead,
        "app.lab.example",
        443,
        requestedBy,
        "Review needed",
        DateTimeOffset.UtcNow,
        DateTimeOffset.UtcNow.AddHours(1),
        ApprovalStatus.Pending,
        null,
        null,
        null);
}