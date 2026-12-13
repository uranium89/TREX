using System.Net;

using BlazorBlueprint.Components;
using BlazorBlueprint.Primitives;

using Bunit;

using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Credentials;
using Trex.Application.Governance.Contracts;
using Trex.Application.Identity;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;
using Trex.Web.Components.Engagements.Tabs;
using Trex.Web.Components.Pages;
using Trex.Web.Components.Shared;

namespace Trex.Web.Tests;

public sealed class EngagementDetailGovernanceTests
{
    [Fact]
    public async Task EngagementDetail_shows_roe_alert_requires_pause_confirmation_and_preserves_tab_query()
    {
        await using var context = new BunitContext();
        var id = Guid.NewGuid();
        var handler = context.AddTrexWebTestServices(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == $"/api/governance/engagements/{id}")
            {
                return StubHttpMessageHandler.JsonResponse(new EngagementDetailView(
                    id, "Core Web Audit", EngagementState.Running,
                    DateTimeOffset.UtcNow.AddHours(-2), DateTimeOffset.UtcNow,
                    null, null, null, null, null, null, []));
            }

            if (path == $"/api/governance/engagements/{id}/roe")
            {
                return StubHttpMessageHandler.JsonResponse(Array.Empty<RoeSummary>());
            }

            if (path == $"/api/governance/engagements/{id}/audit")
            {
                return StubHttpMessageHandler.JsonResponse(Array.Empty<AuditEntryView>());
            }

            if (path == $"/api/governance/engagements/{id}/broadcast")
            {
                return StubHttpMessageHandler.JsonResponse(new BroadcastPage([], null));
            }

            if (path == $"/api/governance/engagements/{id}/pause" && request.Method == HttpMethod.Post)
            {
                return StubHttpMessageHandler.JsonResponse(new { });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var nav = context.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/engagements/{id}?tab=broadcast");

        var cut = context.Render(builder =>
        {
            builder.OpenComponent<BbPortalHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<EngagementDetail>(1);
            builder.AddAttribute(2, nameof(EngagementDetail.Id), id);
            builder.CloseComponent();
        });

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("No approved RoE", cut.Markup);
            Assert.Contains("No activity yet.", cut.Markup);
        });

        var pauseBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Pause");
        await pauseBtn.ClickAsync();

        Assert.DoesNotContain(handler.Requests, r => r.RequestUri?.AbsolutePath == $"/api/governance/engagements/{id}/pause");
        Assert.True(cut.FindComponent<ConfirmActionDialog>().Instance.Open);

        var confirmBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Confirm pause", StringComparison.Ordinal));
        await confirmBtn.ClickAsync();

        Assert.Contains(handler.Requests, r => r.RequestUri?.AbsolutePath == $"/api/governance/engagements/{id}/pause");
    }

    [Fact]
    public async Task InterceptionApprovalTab_blocks_self_approval_and_allows_other_requesters()
    {
        await using var context = new BunitContext();
        var engagementId = Guid.NewGuid();
        var selfApprovalId = Guid.NewGuid();
        var otherApprovalId = Guid.NewGuid();

        context.AddTrexWebTestServices(
            responder: request =>
            {
                var path = request.RequestUri?.AbsolutePath ?? string.Empty;
                if (path == $"/api/governance/engagements/{engagementId}")
                {
                    return StubHttpMessageHandler.JsonResponse(new EngagementDetailView(
                        engagementId, "Audit", EngagementState.Running,
                        DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
                        null, null, null, null, null, null,
                        [
                            new ApprovalSummary(
                                selfApprovalId, engagementId, "nuclei", ActionClass.ActiveIntrusive,
                                "app.lab.local", 443, "alice", "Scan",
                                DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(30),
                                ApprovalStatus.Pending, null, null, null),
                            new ApprovalSummary(
                                otherApprovalId, engagementId, "sqlmap", ActionClass.ActiveIntrusive,
                                "api.lab.local", 443, "bob", "Verify",
                                DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(30),
                                ApprovalStatus.Pending, null, null, null)
                        ]));
                }

                if (path == $"/api/governance/engagements/{engagementId}/approvals/history")
                {
                    return StubHttpMessageHandler.JsonResponse(Array.Empty<ApprovalSummary>());
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            },
            configValues: new Dictionary<string, string?>
            {
                ["Trex:WebActorId"] = "alice"
            });

        var cut = context.Render<InterceptionApprovalTab>(p => p
            .Add(x => x.EngagementId, engagementId));

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Self-approval blocked", cut.Markup);
            Assert.Equal(1, cut.FindAll("button").Count(b => b.TextContent.Trim() == "Allow"));
            Assert.Equal(1, cut.FindAll("button").Count(b => b.TextContent.Trim() == "Deny"));
        });
    }

    [Fact]
    public async Task CredentialsTab_opens_store_dialog_and_requires_confirmation_before_audited_reveal()
    {
        await using var context = new BunitContext();
        var engagementId = Guid.NewGuid();
        var credentialId = Guid.NewGuid();

        var handler = context.AddTrexWebTestServices(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/auth/me")
            {
                return StubHttpMessageHandler.JsonResponse(new CurrentSessionView(
                    "alice", "default", ["Operator"], ["ReadRawEvidence"]));
            }

            if (path == $"/api/governance/engagements/{engagementId}/credentials")
            {
                return StubHttpMessageHandler.JsonResponse(new[]
                {
                    new CredentialListItem(
                        credentialId, engagementId, "svc-app", "https://app.lab.local",
                        "ApiKey", "evidence:1", "sk-****99", DateTimeOffset.UtcNow)
                });
            }

            if (path == $"/api/governance/credentials/{credentialId}/reveal" && request.Method == HttpMethod.Post)
            {
                return StubHttpMessageHandler.JsonResponse(new { secret = "sk-live-secret-99" });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var cut = context.Render(builder =>
        {
            builder.OpenComponent<BbPortalHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<CredentialsTab>(1);
            builder.AddAttribute(2, nameof(CredentialsTab.EngagementId), engagementId);
            builder.CloseComponent();
        });

        cut.WaitForAssertion(() => Assert.Contains("svc-app", cut.Markup));

        var addBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Add credential", StringComparison.Ordinal));
        await addBtn.ClickAsync();
        Assert.True(cut.FindComponent<BbDialog>().Instance.Open);

        var cancelAdd = cut.FindAll("button").First(b => b.TextContent.Trim() == "Cancel");
        await cancelAdd.ClickAsync();

        var revealBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Reveal (Audited)", StringComparison.Ordinal));
        await revealBtn.ClickAsync();

        Assert.DoesNotContain(handler.Requests, r => r.RequestUri?.AbsolutePath == $"/api/governance/credentials/{credentialId}/reveal");
        Assert.True(cut.FindComponent<ConfirmActionDialog>().Instance.Open);

        var confirmBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Confirm reveal", StringComparison.Ordinal));
        await confirmBtn.ClickAsync();

        Assert.Contains(handler.Requests, r => r.RequestUri?.AbsolutePath == $"/api/governance/credentials/{credentialId}/reveal");
    }
}