using AzCfg.Core.Model;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Tests.Features.Project.Fakes;
using Bunit;
using static AzCfg.Ui.Tests.Features.Browse.BrowseFixtures;
using CodeEditor = AzCfg.Ui.Components.Editors.CodeEditor;

namespace AzCfg.Ui.Tests.Features.Browse;

/// <summary>Browse on an App Service / Function App remote is read-only and loads the resolved environment (ADR 0014 amendment 3 rule 2).</summary>
public sealed class BrowseRemoteTests : BrowseContext
{
    private ProjectSession OnRemote()
    {
        var session = Seed([Plain("Db:Host", "h1")]);
        Workspace.UpdateBinding(ProjectId, Binding() with { Remotes = [FakeRemoteService.Remote("func", "dev", "orders-func-dev")] });
        session.SetRemote("func");
        return session;
    }

    [Fact]
    public void Remote_LoadsTheResolvedEnvironment_AndNamesTheAppInTheColumn()
    {
        var session = OnRemote();
        var cut = RenderBrowse(session);
        Assert.Equal(["dev@func"], Config.Loads);
        Assert.Equal("func", session.View!.Environment.Remote!.Name);
        Assert.Contains(cut.FindAll("[role=columnheader]"), h => h.TextContent.Contains("App settings · orders-func-dev"));
    }

    [Fact]
    public void Remote_HasNoEditAffordances()
    {
        var cut = RenderBrowse(OnRemote());
        Assert.False(HasButton(cut, "+ Add key"));
        ClickRow(cut, "Db:Host");
        Assert.False(HasButton(cut, "Edit"));
        Assert.False(HasButton(cut, "Set secret value"));
        Assert.False(HasButton(cut, "Delete"));

        cut.Find("[data-path=\"Db:Host\"] .az-browse-cell").ContextMenu();
        var items = cut.FindAll(".az-browse-menu [role=menuitem]").Select(i => i.TextContent.Trim()).ToList();
        Assert.DoesNotContain("Edit value", items);
        Assert.DoesNotContain("Delete", items);
        Assert.Contains("Copy key", items);
    }

    [Fact]
    public void Remote_DoubleClickAndDelete_DoNotStartAnEdit()
    {
        var session = OnRemote();
        var cut = RenderBrowse(session);
        ClickRow(cut, "Db:Host");
        Press(cut, "Db:Host", "F2");
        Press(cut, "Db:Host", "Delete");
        Assert.Empty(cut.FindAll("input[aria-label='Value of Db:Host']"));
        Assert.Null(session.DraftFor("dev"));
    }

    [Fact]
    public void Remote_JsonView_IsReadOnly()
    {
        var session = OnRemote();
        session.SetJsonView(true);
        var cut = RenderBrowse(session);
        Assert.True(cut.FindComponent<CodeEditor>().Instance.ReadOnly);
    }

    [Fact]
    public void AppConfiguration_StaysEditable()
    {
        var cut = RenderBrowse(Seed([Plain("Db:Host", "h1", "h1")]));
        Assert.True(HasButton(cut, "+ Add key"));
    }
}
