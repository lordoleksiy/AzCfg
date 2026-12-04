using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Sync;
using Bunit;
using static AzCfg.Ui.Tests.Features.Browse.BrowseFixtures;

namespace AzCfg.Ui.Tests.Features.Browse;

/// <summary>ADR 0019 D3 in the UI: a refused local write shows "File changed outside azcfg · Reload"; Reload re-reads; drafts are untouched.</summary>
public sealed class BrowseLocalFileChangedTests : BrowseContext
{
    private void EditLocal(IRenderedComponent<AzCfg.Ui.Features.Browse.BrowseView> cut)
    {
        ClickRow(cut, "Db:Host");
        Button(cut, "Edit local").Click();
        cut.Find("input[aria-label=\"Local value\"]").Input("local2");
        Button(cut, "Save").Click();
    }

    [Fact]
    public void RefusedLocalWrite_ShowsTheBarWithReload_AndKeepsTheDrafts()
    {
        var session = Seed([Plain("Db:Host", "h1", "h1")]);
        session.SetDraft("dev", new(Binding(), Dev, "{}", "{}", new Dictionary<DraftKey, DraftSecret>()), 1);
        var cut = RenderBrowse(session);
        LocalValues.Failure = new LocalFileChangedException("appsettings.local.json");

        EditLocal(cut);

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("File changed outside azcfg", cut.Markup);
            Assert.Contains("appsettings.local.json", cut.Markup);
            Assert.Contains("Reload", cut.FindAll("fluent-button").Select(b => b.TextContent.Trim()));
        });
        Assert.Empty(LocalValues.Calls);
        Assert.Single(Config.Loads);
        Assert.NotNull(session.DraftFor("dev"));
    }

    [Fact]
    public void Reload_ReadsTheLocalFilesAgainReusingTheRemote_AndShowsTheNewContent()
    {
        Config.Summary = new("dev", true, 0, 0, [], [], [], 0);
        var session = Seed([Plain("Db:Host", "h1", "h1")]);
        var cut = RenderBrowse(session);
        LocalValues.Failure = new LocalFileChangedException("appsettings.local.json");
        EditLocal(cut);
        cut.WaitForAssertion(() => Assert.Contains("File changed outside azcfg", cut.Markup));
        LocalValues.Failure = null;
        Config.Rows = [Plain("Db:Host", "h1", "edited-elsewhere")];

        cut.FindAll("fluent-button").First(b => b.TextContent.Trim() == "Reload").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.DoesNotContain("File changed outside azcfg", cut.Markup);
            Assert.Contains("edited-elsewhere", cut.Markup);
        });
        Assert.Equal(2, Config.Loads.Count);
        Assert.Equal([false, true], Config.Reused);
    }
}
