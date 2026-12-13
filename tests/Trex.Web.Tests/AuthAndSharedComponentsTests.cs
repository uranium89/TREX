using BlazorBlueprint.Components;
using BlazorBlueprint.Primitives;

using Bunit;

using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Identity;
using Trex.Domain.Engagements;
using Trex.Domain.Findings;
using Trex.Domain.Governance;
using Trex.Web.Components.Pages;
using Trex.Web.Components.Shared;

namespace Trex.Web.Tests;

public sealed class AuthAndSharedComponentsTests
{
    [Fact]
    public async Task Login_renders_post_forms_and_html_encodes_error_parameter()
    {
        await using var context = new BunitContext();
        context.AddTrexWebTestServices();

        var nav = context.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(nav.GetUriWithQueryParameter("error", "<script>alert('xss')</script>"));

        var cut = context.Render<Login>();

        var accountForm = cut.Find("form[action='/login/account']");
        Assert.Equal("post", accountForm.GetAttribute("method"));

        var email = accountForm.QuerySelector("input[name='email']");
        var password = accountForm.QuerySelector("input[name='password']");
        Assert.NotNull(email);
        Assert.Equal("username", email.GetAttribute("autocomplete"));
        Assert.NotNull(password);
        Assert.Equal("current-password", password.GetAttribute("autocomplete"));

        Assert.Contains("&lt;script&gt;", cut.Markup);
        Assert.DoesNotContain("<script>", cut.Markup);
        Assert.Contains("<script>alert('xss')</script>", cut.Find("[role='alert']").TextContent);

        var trigger = cut.FindComponent<BbAccordionTrigger>();
        await trigger.Find("button").ClickAsync();

        var exchangeForm = cut.Find("form[action='/login/exchange']");
        Assert.Equal("post", exchangeForm.GetAttribute("method"));
        var idToken = exchangeForm.QuerySelector("textarea[name='idToken']");
        Assert.NotNull(idToken);
        Assert.Equal("off", idToken.GetAttribute("autocomplete"));
    }

    [Fact]
    public async Task ChangePassword_preserves_post_form_and_password_constraints()
    {
        await using var context = new BunitContext();
        context.AddTrexWebTestServices(request =>
            request.RequestUri?.AbsolutePath == "/auth/me"
                ? StubHttpMessageHandler.JsonResponse(new CurrentSessionView(
                    "alice@trex.local",
                    "default",
                    ["Operator"],
                    []))
                : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));

        var cut = context.Render<ChangePassword>();

        var form = cut.Find("form[action='/account/password/change']");
        Assert.Equal("post", form.GetAttribute("method"));

        var current = form.QuerySelector("input[name='currentPassword']");
        var next = form.QuerySelector("input[name='newPassword']");
        var confirm = form.QuerySelector("input[name='confirmPassword']");
        Assert.NotNull(current);
        Assert.Equal("current-password", current.GetAttribute("autocomplete"));
        Assert.NotNull(next);
        Assert.Equal("12", next.GetAttribute("minlength"));
        Assert.Equal("128", next.GetAttribute("maxlength"));
        Assert.NotNull(confirm);
        Assert.Equal("12", confirm.GetAttribute("minlength"));
    }

    [Fact]
    public async Task ConfirmActionDialog_invokes_OnConfirm_only_when_confirmed()
    {
        await using var context = new BunitContext();
        context.AddTrexWebTestServices();

        var confirmed = false;
        var cancelled = false;
        var open = true;

        var cut = context.Render(builder =>
        {
            builder.OpenComponent<BbPortalHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<ConfirmActionDialog>(1);
            builder.AddAttribute(2, nameof(ConfirmActionDialog.Open), open);
            builder.AddAttribute(3, nameof(ConfirmActionDialog.OpenChanged),
                Microsoft.AspNetCore.Components.EventCallback.Factory.Create<bool>(this, v => open = v));
            builder.AddAttribute(4, nameof(ConfirmActionDialog.Title), "Abort engagement?");
            builder.AddAttribute(5, nameof(ConfirmActionDialog.ConfirmLabel), "Abort");
            builder.AddAttribute(6, nameof(ConfirmActionDialog.CancelLabel), "Keep running");
            builder.AddAttribute(7, nameof(ConfirmActionDialog.IsDestructive), true);
            builder.AddAttribute(8, nameof(ConfirmActionDialog.OnConfirm),
                Microsoft.AspNetCore.Components.EventCallback.Factory.Create(this, () => confirmed = true));
            builder.AddAttribute(9, nameof(ConfirmActionDialog.OnCancel),
                Microsoft.AspNetCore.Components.EventCallback.Factory.Create(this, () => cancelled = true));
            builder.CloseComponent();
        });

        var buttons = cut.FindAll("button");
        var cancelButton = buttons.First(b => b.TextContent.Contains("Keep running", StringComparison.Ordinal));
        await cancelButton.ClickAsync();

        Assert.False(confirmed);
        Assert.True(cancelled);
        Assert.False(open);

        open = true;
        cut.Render();
        var confirmButton = cut.FindAll("button").First(b => b.TextContent.Contains("Abort", StringComparison.Ordinal));
        await confirmButton.ClickAsync();

        Assert.True(confirmed);
        Assert.False(open);
    }

    [Fact]
    public async Task StatusBadge_maps_domain_enums_and_severities()
    {
        await using var context = new BunitContext();
        context.AddTrexWebTestServices();

        foreach (var state in Enum.GetValues<EngagementState>())
        {
            var cut = context.Render<StatusBadge>(p => p.Add(x => x.Status, state));
            Assert.Contains(state.ToString(), cut.Markup);
        }

        foreach (var approval in Enum.GetValues<ApprovalStatus>())
        {
            var cut = context.Render<StatusBadge>(p => p.Add(x => x.Status, approval));
            Assert.Contains(approval.ToString(), cut.Markup);
        }

        foreach (var finding in Enum.GetValues<FindingStatus>())
        {
            var cut = context.Render<StatusBadge>(p => p.Add(x => x.Status, finding));
            Assert.Contains(finding.ToString(), cut.Markup);
        }

        foreach (var severity in new[] { "Critical", "High", "Medium", "Low", "Info" })
        {
            var cut = context.Render<StatusBadge>(p => p.Add(x => x.Status, severity));
            Assert.Contains(severity, cut.Markup);
        }
    }

    [Fact]
    public async Task PaginationBar_disables_previous_on_first_page_and_next_on_last_page()
    {
        await using var context = new BunitContext();
        context.AddTrexWebTestServices();

        var firstPage = context.Render<PaginationBar>(p => p
            .Add(x => x.Page, 1)
            .Add(x => x.PageSize, 10)
            .Add(x => x.TotalCount, 25));

        var prevOnFirst = firstPage.FindComponent<BbPaginationPrevious>();
        var nextOnFirst = firstPage.FindComponent<BbPaginationNext>();
        Assert.True(prevOnFirst.Find("button").HasAttribute("disabled"));
        Assert.False(nextOnFirst.Find("button").HasAttribute("disabled"));

        var lastPage = context.Render<PaginationBar>(p => p
            .Add(x => x.Page, 3)
            .Add(x => x.PageSize, 10)
            .Add(x => x.TotalCount, 25));

        var prevOnLast = lastPage.FindComponent<BbPaginationPrevious>();
        var nextOnLast = lastPage.FindComponent<BbPaginationNext>();
        Assert.False(prevOnLast.Find("button").HasAttribute("disabled"));
        Assert.True(nextOnLast.Find("button").HasAttribute("disabled"));
    }

    [Fact]
    public async Task PageSkeleton_renders_accessible_loading_status()
    {
        await using var context = new BunitContext();
        context.AddTrexWebTestServices();

        var cut = context.Render<PageSkeleton>(p => p
            .Add(x => x.Cards, 2)
            .Add(x => x.Rows, 3)
            .Add(x => x.Label, "Loading tasks…"));

        var status = cut.Find("[role='status']");
        Assert.Equal("polite", status.GetAttribute("aria-live"));
        Assert.Equal(7, cut.FindComponents<BbSkeleton>().Count);
    }
}