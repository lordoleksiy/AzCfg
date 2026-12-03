using AzCfg.Core.Model;
using AzCfg.Ui.Tests.Features.Browse;
using AzCfg.Ui.Tests.Features.Project.Fakes;
using Bunit;
using static AzCfg.Ui.Tests.Features.Browse.BrowseFixtures;

namespace AzCfg.Ui.Tests.Features.Project;

/// <summary>The remote picker of the project header (ADR 0014 amendment 3 rule 1).</summary>
public sealed class RemotePickerTests : BrowseContext
{
    private static ProjectBinding WithFunc() => Binding() with { Remotes = [FakeRemoteService.Remote("func", "dev", "orders-func-dev")] };

    private IRenderedComponent<AzCfg.Ui.Features.Project.ProjectTab> Open(string env = "dev", bool remotes = true)
    {
        var session = Seed([Plain("Db:Host", "h1", "h1")], env: env);
        if (remotes)
        {
            Workspace.UpdateBinding(ProjectId, WithFunc());
        }

        var cut = RenderTab(session);
        cut.WaitForAssertion(() => Assert.NotNull(session.View));
        return cut;
    }

    [Fact]
    public void Picker_WithoutRemotes_IsHidden()
    {
        var cut = Open(remotes: false);
        Assert.Empty(cut.FindAll("select[aria-label=Remote]"));
    }

    [Fact]
    public void Picker_ListsAppConfigurationAndTheBoundApp()
    {
        var cut = Open();
        var options = cut.FindAll("select[aria-label=Remote] option");
        Assert.Equal(["App Configuration", "App settings of orders-func-dev"], options.Select(o => o.TextContent.Trim()));
        Assert.All(options, o => Assert.False(o.HasAttribute("disabled")));
    }

    [Fact]
    public void Picker_RemoteWithoutResourceForTheEnvironment_IsDisabled()
    {
        var cut = Open(env: "prod");
        var option = cut.FindAll("select[aria-label=Remote] option")[1];
        Assert.True(option.HasAttribute("disabled"));
        Assert.Contains("(not bound)", option.TextContent);
    }

    [Fact]
    public void Select_Remote_CallsSetRemote_AndAppConfigurationClearsIt()
    {
        var cut = Open();
        var session = Sessions.GetOrCreate(ProjectId);
        cut.Find("select[aria-label=Remote]").Change("func");
        Assert.Equal("func", session.SelectedRemote);

        cut.Find("select[aria-label=Remote]").Change(string.Empty);
        Assert.Null(session.SelectedRemote);
    }

    [Fact]
    public void ChangingToAnEnvironmentWithoutTheRemote_FallsBackToAppConfiguration()
    {
        var cut = Open();
        var session = Sessions.GetOrCreate(ProjectId);
        session.SetRemote("func");
        cut.WaitForAssertion(() => Assert.Equal("func", session.SelectedRemote));

        session.SetEnvironment("prod");
        cut.WaitForAssertion(() => Assert.Null(session.SelectedRemote));
    }

    [Fact]
    public void Overflow_AddApp_OpensTheDialogAndSavesWithTheDerivedName()
    {
        Remotes.Apps = [FakeRemoteService.App("shop-api-dev"), FakeRemoteService.App("other")];
        var cut = Open(remotes: false);
        cut.Find("fluent-button[title=More]").Click();
        cut.FindAll(".az-project-menu [role=menuitem]").First(i => i.TextContent.Contains("Add App Service")).Click();
        Providers.WaitForAssertion(() => Assert.Equal(2, Providers.FindAll(".az-bind-app-item").Count));

        Providers.FindAll(".az-bind-app-item").First(i => i.TextContent.Contains("shop-api-dev")).Click();
        Assert.Equal("shop-api", Providers.Find("input[aria-label='Remote name']").GetAttribute("value"));
        Providers.WaitForAssertion(() => Providers.FindAll("fluent-button").First(b => b.TextContent.Trim() == "Bind app").Click());

        Providers.WaitForAssertion(() => Assert.Single(Remotes.Saved));
        var saved = Remotes.Saved[0];
        Assert.Equal(("shop-api", "dev", FakeRemoteService.App("shop-api-dev").Id), saved);
        Assert.Contains(CurrentBinding!.Remotes!, r => r.Name == "shop-api");
    }
}
