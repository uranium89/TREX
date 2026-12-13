using BlazorBlueprint.Components;
using BlazorBlueprint.Primitives;

using Bunit;

using Trex.Web.Components.Layout;

namespace Trex.Web.Tests;

public sealed class ShellSetupTests
{
    [Fact]
    public async Task MainLayout_mounts_portal_toast_and_dialog_providers()
    {
        await using var context = new BunitContext();
        context.AddTrexWebTestServices();

        var cut = context.Render<MainLayout>();

        Assert.NotNull(cut.FindComponent<BbPortalHost>());
        Assert.NotNull(cut.FindComponent<BbToastProvider>());
        Assert.NotNull(cut.FindComponent<BbDialogProvider>());
        Assert.NotNull(cut.Find("a.skip-link"));
        Assert.NotNull(cut.Find("main#main"));
    }
}