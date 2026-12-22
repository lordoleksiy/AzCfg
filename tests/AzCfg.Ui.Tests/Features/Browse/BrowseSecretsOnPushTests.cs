using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Sync;
using AzCfg.Ui.Tests.Features.Browse.Fakes;
using Bunit;
using static AzCfg.Ui.Tests.Features.Browse.BrowseFixtures;

namespace AzCfg.Ui.Tests.Features.Browse;

/// <summary>ADR 0018 in Browse: no scope markers for local.settings.json (D6), Key Vault reference on Add key (D2), global delete (D3), duplicate marker (D4).</summary>
public sealed class BrowseSecretsOnPushTests : BrowseContext
{
    private static readonly LocalTargetBinding LocalSettings = new(LocalTargetKind.LocalSettings, ProjectId, LocalFileFormat.FlatDictionary);

    private static ConfigRow InLocalSettings(string key) =>
        new(key, DiffKind.Unchanged, false, false, new LocalCell("v", false, LocalSettings, ConfigScope.Service),
            new RemoteCell("v", false, null, null, null, ConfigScope.Service, null, null));

    [Fact]
    public void ContextMenu_LocalSettingsSource_NeverOffersMarkAsGlobal()
    {
        var cut = RenderBrowse(Seed([InLocalSettings("Db:Host"), Plain("Db:Port", "1", "1")]));

        cut.Find("[data-path=\"Db:Host\"] .az-browse-more").Click();
        Assert.DoesNotContain(cut.FindAll("[role=menuitem]"), i => i.TextContent.StartsWith("Mark as", StringComparison.Ordinal));
        cut.Find(".az-browse-menu-backdrop").Click();

        cut.Find("[data-path=\"Db:Port\"] .az-browse-more").Click();
        Assert.Contains(cut.FindAll("[role=menuitem]"), i => i.TextContent == "Mark as global");
    }

    [Fact]
    public void Inspector_LocalSettingsSource_NeverOffersMarkAsGlobal()
    {
        var cut = RenderBrowse(Seed([InLocalSettings("Db:Host")]));
        ClickRow(cut, "Db:Host");

        Assert.Contains(cut.FindAll("fluent-button"), b => b.TextContent.Trim() == "Edit local");
        Assert.DoesNotContain(cut.FindAll("fluent-button"), b => b.TextContent.Trim().StartsWith("Mark as", StringComparison.Ordinal));
    }

    [Fact]
    public void AddKey_KeyVaultReference_DraftsAKvObjectWithoutValue()
    {
        var session = Seed([Plain("Db:Host", "h1", "h1")]);
        var cut = RenderBrowse(session);
        Button(cut, "+ Add key").Click();
        cut.Find("input[aria-label=\"New key\"]").Input("Api:Key");
        cut.Find("input[aria-label=\"Key Vault reference\"]").Change(true);
        cut.Find("input[aria-label=\"Secret name\"]").Input("shared--api-key");
        Button(cut, "Add").Click();

        cut.WaitForAssertion(() => Assert.Equal(1, session.PendingCount("dev")));
        Assert.Contains("SetSecretReference Service:Api:Key=shared--api-key", Drafts.Calls);
        Assert.Contains("shared--api-key", session.DraftFor("dev")!.Json);
        Assert.Contains("@kv", session.DraftFor("dev")!.Json);
        Assert.DoesNotContain("\"value\"", session.DraftFor("dev")!.Json);
        Assert.Empty(session.DraftFor("dev")!.Secrets);
    }

    [Fact]
    public void AddKey_KeyVaultReference_OffersEnabledSecretNamesOfTheVault()
    {
        SecretNames.Names.AddRange([new("shared--api-key", true), new("shared--old", false), new("orders--db", true)]);
        var cut = RenderBrowse(Seed([Plain("Db:Host", "h1", "h1")]));
        Button(cut, "+ Add key").Click();
        cut.Find("input[aria-label=\"Key Vault reference\"]").Change(true);

        cut.WaitForAssertion(() => Assert.Equal(["shared--api-key", "orders--db"], cut.FindAll("datalist#az-secret-names option").Select(o => o.GetAttribute("value") ?? string.Empty).ToArray()));
        Assert.Equal("az-secret-names", cut.Find("input[aria-label=\"Secret name\"]").GetAttribute("list"));
        Assert.Equal(1, SecretNames.Calls);
    }

    [Fact]
    public void AddKey_KeyVaultReference_ListingFailure_ShowsErrorAndKeepsTypedFallback()
    {
        SecretNames.Failure = new UnauthorizedAccessException("no permission");
        var session = Seed([Plain("Db:Host", "h1", "h1")]);
        var cut = RenderBrowse(session);
        Button(cut, "+ Add key").Click();
        cut.Find("input[aria-label=\"New key\"]").Input("Api:Key");
        cut.Find("input[aria-label=\"Key Vault reference\"]").Change(true);

        cut.WaitForAssertion(() => Assert.Contains("Could not list secrets", cut.Find(".az-secret-picker-error").TextContent));
        Assert.Empty(cut.FindAll("datalist#az-secret-names option"));
        cut.Find("input[aria-label=\"Secret name\"]").Input("typed--name");
        Button(cut, "Add").Click();

        cut.WaitForAssertion(() => Assert.Contains("SetSecretReference Service:Api:Key=typed--name", Drafts.Calls));
    }

    [Fact]
    public void Delete_GlobalKey_IsAllowedAndDraftsTheRemoval()
    {
        Sync.ExportJson = "{\"@global\":{\"Feature\":{\"On\":\"true\"}}}";
        var session = Seed([Plain("Feature:On", "true", "true", scope: ConfigScope.Global)]);
        var cut = RenderBrowse(session);
        ClickRow(cut, "Feature:On");

        var delete = Button(cut, "Delete");
        Assert.False(delete.HasAttribute("disabled"));
        delete.Click();

        cut.WaitForAssertion(() => Assert.Equal(1, session.PendingCount("dev")));
        Assert.Contains("Remove Global:Feature:On", Drafts.Calls);
    }

    [Fact]
    public void DuplicateLocalKey_ShowsAWarningMarkerWithTheMessage()
    {
        Config.Warnings = [new SyncWarning(SyncWarningKind.DuplicateLocalKey, "Db:Host", "'Db:Host' is in both appsettings.local.json and user-secrets.")];
        var cut = RenderBrowse(Seed([Plain("Db:Host", "h1", "h1"), Plain("Db:Port", "1", "1")]));

        var marker = cut.Find("[data-path=\"Db:Host\"] .az-browse-duplicate");
        Assert.Equal("'Db:Host' is in both appsettings.local.json and user-secrets.", marker.GetAttribute("title"));
        Assert.Empty(cut.FindAll("[data-path=\"Db:Port\"] .az-browse-duplicate"));
    }
}
